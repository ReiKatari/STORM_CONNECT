//! NAT traversal (STUN RFC 5389, UPnP IGD, NAT-PMP RFC 6886), LAN UDP Discovery (:7445), and Wake-on-LAN.

use std::net::{IpAddr, Ipv4Addr, SocketAddr, UdpSocket as StdUdpSocket};
use std::time::Duration;

use anyhow::{bail, Result};
use rand::Rng;
use tokio::net::UdpSocket;

use crate::constants::DEFAULT_LAN_DISCOVERY_PORT;
use crate::models::LanBeaconPacket;

const STUN_SERVERS: &[&str] = &[
    "stun.l.google.com:19302",
    "stun1.l.google.com:19302",
    "stun.cloudflare.com:3478",
];

/// Detect the local IPv4 address preferred for LAN connections.
pub fn detect_local_ipv4() -> String {
    if let Ok(ip) = local_ip_address::local_ip() {
        if let IpAddr::V4(v4) = ip {
            if !v4.is_loopback() {
                return v4.to_string();
            }
        }
    }
    if let Ok(sock) = StdUdpSocket::bind("0.0.0.0:0") {
        if sock.connect("8.8.8.8:80").is_ok() {
            if let Ok(local) = sock.local_addr() {
                return local.ip().to_string();
            }
        }
    }
    "127.0.0.1".to_string()
}

/// Detect a global non-link-local IPv6 address if available.
pub fn detect_global_ipv6() -> Option<String> {
    let ifaces = local_ip_address::list_afinet_netifas().ok()?;
    for (_, ip) in ifaces {
        if let IpAddr::V6(v6) = ip {
            let seg0 = v6.segments()[0];
            if !v6.is_loopback() && (seg0 & 0xE000) == 0x2000 {
                return Some(v6.to_string());
            }
        }
    }
    None
}

/// Query public IPv4 + mapped UDP port via RFC 5389 STUN Binding Request.
pub async fn probe_stun_endpoint() -> Option<String> {
    let sock = UdpSocket::bind("0.0.0.0:0").await.ok()?;
    let mut tx_id = [0u8; 12];
    rand::rng().fill(&mut tx_id);

    let mut req = [0u8; 20];
    req[0] = 0x00;
    req[1] = 0x01; // Binding Request
    req[4..8].copy_from_slice(&0x2112_A442u32.to_be_bytes()); // Magic Cookie
    req[8..20].copy_from_slice(&tx_id);

    for server in STUN_SERVERS {
        let Ok(mut addrs) = tokio::net::lookup_host(*server).await else {
            continue;
        };
        let Some(target) = addrs.find(|a| a.is_ipv4()) else {
            continue;
        };
        if sock.send_to(&req, target).await.is_err() {
            continue;
        }
        let mut buf = [0u8; 512];
        let Ok(Ok((n, _))) = tokio::time::timeout(Duration::from_millis(1600), sock.recv_from(&mut buf)).await else {
            continue;
        };
        if n < 20 || buf[0] != 0x01 || buf[1] != 0x01 || &buf[8..20] != &tx_id {
            continue;
        }
        let mut pos = 20usize;
        while pos + 4 <= n {
            let attr_type = u16::from_be_bytes([buf[pos], buf[pos + 1]]);
            let attr_len = u16::from_be_bytes([buf[pos + 2], buf[pos + 3]]) as usize;
            pos += 4;
            if pos + attr_len > n {
                break;
            }
            if attr_type == 0x0020 && attr_len >= 8 && buf[pos + 1] == 0x01 {
                // XOR-MAPPED-ADDRESS IPv4
                let port = u16::from_be_bytes([buf[pos + 2], buf[pos + 3]]) ^ 0x2112;
                let ip_u32 = u32::from_be_bytes([buf[pos + 4], buf[pos + 5], buf[pos + 6], buf[pos + 7]]) ^ 0x2112_A442;
                let ip = Ipv4Addr::from(ip_u32);
                return Some(format!("{ip}:{port}"));
            }
            if attr_type == 0x0001 && attr_len >= 8 && buf[pos + 1] == 0x01 {
                let port = u16::from_be_bytes([buf[pos + 2], buf[pos + 3]]);
                let ip = Ipv4Addr::new(buf[pos + 4], buf[pos + 5], buf[pos + 6], buf[pos + 7]);
                return Some(format!("{ip}:{port}"));
            }
            pos += (attr_len + 3) & !3;
        }
    }
    None
}

/// Probe custom STORM UDP Signaling server (`SCON_PROBE` -> `SCON_ENDPOINT|ip:port`).
pub async fn probe_udp_signaling(server_host: &str, port: u16) -> Option<String> {
    let bind_local = if server_host == "127.0.0.1" || server_host.eq_ignore_ascii_case("localhost") {
        "127.0.0.1:0"
    } else {
        "0.0.0.0:0"
    };
    let sock = UdpSocket::bind(bind_local).await.ok()?;
    let target = format!("{server_host}:{port}");
    sock.send_to(b"SCON_PROBE", &target).await.ok()?;
    let mut buf = [0u8; 256];
    let Ok(Ok((n, _))) = tokio::time::timeout(Duration::from_millis(1800), sock.recv_from(&mut buf)).await else {
        return None;
    };
    let text = std::str::from_utf8(&buf[..n]).ok()?.trim();
    text.strip_prefix("SCON_ENDPOINT|").map(|s| s.to_string())
}

/// Attempt NAT-PMP (RFC 6886) TCP port mapping on common default gateways (non-blocking, best-effort).
pub async fn try_nat_pmp_tcp_mapping(internal_port: u16, lifetime_secs: u32) -> Option<(String, u16)> {
    let local_ip = detect_local_ipv4();
    let octets: Vec<u8> = local_ip.split('.').filter_map(|s| s.parse().ok()).collect();
    if octets.len() != 4 {
        return None;
    }
    let gateway = format!("{}.{}.{}.1:5351", octets[0], octets[1], octets[2]);
    let sock = UdpSocket::bind("0.0.0.0:0").await.ok()?;

    // 1. Get external address (op 0)
    sock.send_to(&[0x00, 0x00], &gateway).await.ok()?;
    let mut resp = [0u8; 32];
    let Ok(Ok((n, _))) = tokio::time::timeout(Duration::from_millis(800), sock.recv_from(&mut resp)).await else {
        return None;
    };
    if n < 12 || resp[1] != 128 || resp[2] != 0 || resp[3] != 0 {
        return None;
    }
    let ext_ip = Ipv4Addr::new(resp[8], resp[9], resp[10], resp[11]).to_string();

    // 2. Request TCP mapping (op 2)
    let mut req = [0u8; 12];
    req[0] = 0x00;
    req[1] = 0x02; // Map TCP
    req[4..6].copy_from_slice(&internal_port.to_be_bytes());
    req[6..8].copy_from_slice(&internal_port.to_be_bytes());
    req[8..12].copy_from_slice(&lifetime_secs.to_be_bytes());
    sock.send_to(&req, &gateway).await.ok()?;

    let Ok(Ok((n2, _))) = tokio::time::timeout(Duration::from_millis(800), sock.recv_from(&mut resp)).await else {
        return None;
    };
    if n2 < 16 || resp[1] != 130 || resp[2] != 0 || resp[3] != 0 {
        return None;
    }
    let mapped_port = u16::from_be_bytes([resp[10], resp[11]]);
    if mapped_port > 0 {
        Some((ext_ip, mapped_port))
    } else {
        None
    }
}

/// Build a 102-byte Wake-on-LAN Magic Packet (`6 x 0xFF` + `16 x MAC(6)`).
pub fn build_wol_magic_packet(mac_str: &str) -> Result<[u8; 102]> {
    let hex: String = mac_str.chars().filter(|c| c.is_ascii_hexdigit()).collect();
    if hex.len() != 12 {
        bail!("Invalid MAC address (expected 12 hex digits): {mac_str}");
    }
    let mut mac = [0u8; 6];
    for i in 0..6 {
        mac[i] = u8::from_str_radix(&hex[i * 2..i * 2 + 2], 16)?;
    }
    let mut pkt = [0u8; 102];
    pkt[0..6].fill(0xFF);
    for i in 0..16 {
        pkt[6 + i * 6..6 + (i + 1) * 6].copy_from_slice(&mac);
    }
    Ok(pkt)
}

/// Send Wake-on-LAN magic packet via UDP broadcast to ports 9 and 7.
pub async fn send_wake_on_lan(mac_str: &str, broadcast_ip: Option<&str>) -> Result<()> {
    let pkt = build_wol_magic_packet(mac_str)?;
    let sock = UdpSocket::bind("0.0.0.0:0").await?;
    sock.set_broadcast(true)?;
    let dst = broadcast_ip
        .filter(|s| !s.trim().is_empty())
        .unwrap_or("255.255.255.255");
    for port in [9u16, 7u16] {
        let _ = sock.send_to(&pkt, format!("{dst}:{port}")).await;
    }
    Ok(())
}

/// Broadcast a single LAN Discovery beacon on UDP `:7445`.
pub async fn broadcast_lan_beacon(beacon: &LanBeaconPacket) -> Result<()> {
    let sock = UdpSocket::bind("0.0.0.0:0").await?;
    sock.set_broadcast(true)?;
    let raw = serde_json::to_vec(beacon)?;
    let _ = sock
        .send_to(&raw, SocketAddr::from((Ipv4Addr::BROADCAST, DEFAULT_LAN_DISCOVERY_PORT)))
        .await;
    Ok(())
}

/// Bind a reusable UDP socket for receiving LAN Discovery beacons on `:7445`.
pub fn bind_lan_discovery_listener() -> Result<UdpSocket> {
    let s2 = socket2::Socket::new(socket2::Domain::IPV4, socket2::Type::DGRAM, Some(socket2::Protocol::UDP))?;
    s2.set_reuse_address(true)?;
    s2.set_broadcast(true)?;
    s2.set_nonblocking(true)?;
    let addr: SocketAddr = SocketAddr::from((Ipv4Addr::UNSPECIFIED, DEFAULT_LAN_DISCOVERY_PORT));
    s2.bind(&addr.into())?;
    let std_sock: StdUdpSocket = s2.into();
    Ok(UdpSocket::from_std(std_sock)?)
}
