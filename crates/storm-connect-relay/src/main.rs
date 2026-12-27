//! Standalone STORM CONNECT Pure-Rust Relay & UDP Hole-Punching Signaling Server.

use std::net::SocketAddr;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;

use storm_connect_protocol::{DEFAULT_RELAY_PORT, DEFAULT_UDP_SIGNAL_PORT};
use storm_connect_relay::{build_relay_router, run_udp_signaling, RelayHub};

#[tokio::main]
async fn main() -> anyhow::Result<()> {
    let args: Vec<String> = std::env::args().collect();

    let mut http_port: u16 = std::env::var("PORT")
        .or_else(|_| std::env::var("STORM_RELAY_PORT"))
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(DEFAULT_RELAY_PORT);

    let mut udp_port: u16 = std::env::var("STORM_RELAY_UDP_PORT")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(DEFAULT_UDP_SIGNAL_PORT);

    let mut bind_ip = std::env::var("STORM_RELAY_BIND").unwrap_or_else(|_| "0.0.0.0".to_string());

    let mut i = 1;
    while i < args.len() {
        match args[i].as_str() {
            "--port" if i + 1 < args.len() => {
                if let Ok(p) = args[i + 1].parse() {
                    http_port = p;
                }
                i += 2;
            }
            "--udp-port" if i + 1 < args.len() => {
                if let Ok(p) = args[i + 1].parse() {
                    udp_port = p;
                }
                i += 2;
            }
            "--bind" if i + 1 < args.len() => {
                bind_ip = args[i + 1].clone();
                i += 2;
            }
            "--version" => {
                println!("{}", env!("CARGO_PKG_VERSION"));
                return Ok(());
            }
            _ => i += 1,
        }
    }

    let hub = RelayHub::new();
    let router = build_relay_router(hub.clone());
    let http_addr: SocketAddr = format!("{bind_ip}:{http_port}").parse()?;
    let udp_addr: SocketAddr = format!("{bind_ip}:{udp_port}").parse()?;

    let udp_shutdown = Arc::new(AtomicBool::new(false));
    let udp_sd = udp_shutdown.clone();
    tokio::spawn(async move {
        if let Err(e) = run_udp_signaling(udp_addr, udp_sd).await {
            eprintln!("[STORM Relay UDP] error on {udp_addr}: {e}");
        }
    });

    println!(
        "[STORM CONNECT Relay {}] Listening HTTP/WS on {} | UDP Signaling on {}",
        env!("CARGO_PKG_VERSION"),
        http_addr,
        udp_addr
    );

    let listener = tokio::net::TcpListener::bind(http_addr).await?;
    axum::serve(
        listener,
        router.into_make_service_with_connect_info::<SocketAddr>(),
    )
    .with_graceful_shutdown(async move {
        let _ = tokio::signal::ctrl_c().await;
        udp_shutdown.store(true, Ordering::SeqCst);
        hub.stop();
    })
    .await?;

    Ok(())
}
