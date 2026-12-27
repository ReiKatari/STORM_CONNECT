pub mod codec;
pub mod constants;
pub mod crypto;
pub mod models;
pub mod mqtt_mesh;
pub mod net_utils;
pub mod tile_codec;
pub mod transport;

pub use codec::*;
pub use constants::*;
pub use crypto::*;
pub use models::*;
pub use mqtt_mesh::*;
pub use net_utils::*;
pub use tile_codec::*;
pub use transport::*;

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn scon_wire_frame_roundtrip_and_deflate_bomb_cap() {
        let payload = b"STORM CONNECT 2.0.0 PURE RUST WIRE TEST ".repeat(20);
        let raw = encode_packet(PacketType::ChatMessage, &payload, true).unwrap();
        assert_eq!(&raw[0..4], b"SCON");
        assert_eq!(raw[4], PROTOCOL_VERSION);
        assert_eq!(raw[5], PacketType::ChatMessage as u8);
        assert_eq!(raw[6], FLAG_COMPRESSED);

        let dec = decode_wire_frame(&raw).unwrap();
        assert_eq!(dec.packet_type, PacketType::ChatMessage);
        assert_eq!(dec.flags, 0);
        assert_eq!(dec.payload, payload);

        // Deflate bomb cap must reject oversized expansion
        let zeros = vec![0u8; 64 * 1024];
        let comp = compress_raw_deflate(&zeros).unwrap();
        assert!(decompress_raw_deflate(&comp, 4096).is_err());
    }

    #[test]
    fn ecdh_p256_hkdf_aes_gcm_sas_and_replay_protection() {
        let client = CryptoSession::new();
        let host = CryptoSession::new();

        assert_eq!(client.local_public_key_uncompressed().len(), 65);
        assert_eq!(client.local_public_key_uncompressed()[0], 0x04);

        let sas_c = client.derive_keys(host.local_public_key_uncompressed(), true).unwrap();
        let sas_h = host.derive_keys(client.local_public_key_uncompressed(), false).unwrap();
        assert_eq!(sas_c, sas_h);
        assert_eq!(sas_c.len(), 14); // XXXX-XXXX-XXXX

        let enc1 = client.seal_envelope(PacketType::Hello, 0, b"hello-host").unwrap();
        let enc2 = client.seal_envelope(PacketType::Ping, 0, &encode_ping_pong(123456)).unwrap();

        // Out-of-order delivery works within 64-seq window
        let (t2, _, b2) = host.open_envelope(&enc2).unwrap();
        assert_eq!(t2, PacketType::Ping);
        assert_eq!(decode_ping_pong(&b2), 123456);

        let (t1, _, b1) = host.open_envelope(&enc1).unwrap();
        assert_eq!(t1, PacketType::Hello);
        assert_eq!(b1, b"hello-host");

        // Replay of either frame MUST fail
        assert!(host.open_envelope(&enc1).is_err());
        assert!(host.open_envelope(&enc2).is_err());

        // Host -> Client directional key works
        let reply = host.seal_envelope(PacketType::Pong, 0, b"ok").unwrap();
        let (tr, _, br) = client.open_envelope(&reply).unwrap();
        assert_eq!(tr, PacketType::Pong);
        assert_eq!(br, b"ok");
    }

    #[test]
    fn pbkdf2_challenge_proof_constant_time_verify() {
        let salt = b"0123456789ABCDEF";
        let nonce = b"challenge-nonce-32-bytes-example";
        let stored = hash_password("StormSecret2026!", salt);
        let proof = compute_challenge_proof("StormSecret2026!", salt, nonce);
        assert!(verify_challenge_proof(&stored, nonce, &proof));
        assert!(!verify_challenge_proof(&stored, nonce, &compute_challenge_proof("WrongPass", salt, nonce)));
    }

    #[test]
    fn mqtt_varint_and_chunk_reassembly_with_dedup() {
        assert_eq!(parse_mqtt_remaining_length(&[0x05], 0).unwrap(), Some((5, 1)));
        assert_eq!(parse_mqtt_remaining_length(&[0xC1, 0x02], 0).unwrap(), Some((321, 2)));
        // 5-byte malformed varint MUST error
        assert!(parse_mqtt_remaining_length(&[0x80, 0x80, 0x80, 0x80, 0x01], 0).is_err());

        let big: Vec<u8> = (0..(30 * 1024)).map(|i| (i % 251) as u8).collect();
        let chunks = split_into_mqtt_chunks(77, &big);
        assert_eq!(chunks.len(), 3);

        let mut re = ChunkReassembler::new();
        assert!(re.push_chunk(&chunks[0]).is_none());
        // Duplicate chunk 0 ignored
        assert!(re.push_chunk(&chunks[0]).is_none());
        assert!(re.push_chunk(&chunks[2]).is_none());
        let assembled = re.push_chunk(&chunks[1]).unwrap();
        assert_eq!(assembled, big);
    }

    #[test]
    fn binary_input_filechunk_invite_pathutils_and_wol() {
        let m = MouseInputEvent { norm_x: 0.25, norm_y: 0.75, button: 1, action: 1, wheel_delta: -120 };
        assert_eq!(MouseInputEvent::from_bytes(&m.to_bytes()).unwrap(), m);

        let k = KeyboardInputEvent { vk: 0x41, scan: 0x1E, is_up: false, is_extended: false, unicode_char: 'A' as u16 };
        assert_eq!(KeyboardInputEvent::from_bytes(&k.to_bytes()).unwrap(), k);

        let fc = encode_file_chunk("abc123", b"payload-data");
        let (tid, data) = decode_file_chunk(&fc).unwrap();
        assert_eq!(tid, "abc123");
        assert_eq!(data, b"payload-data");

        let inv = InviteCodePayload {
            storm_id: "123456789".into(),
            host_name: "STORM-PC".into(),
            direct_port: 7440,
            lan_ip: Some("192.168.1.50".into()),
            vpn_ip: None,
            public_ipv4: Some("203.0.113.5".into()),
            mapped_tcp_port: 7440,
            stun_udp_endpoint: Some("203.0.113.5:51234".into()),
            global_ipv6: None,
        };
        let code = encode_invite_code(&inv).unwrap();
        assert!(code.starts_with("SC1-"));
        let inv2 = decode_invite_code(&code).unwrap();
        assert_eq!(inv2.storm_id, "123456789");
        assert_eq!(inv2.host_name, "STORM-PC");

        assert_eq!(sanitize_file_name(r"..\..\evil\secret.txt"), "secret.txt");
        assert_eq!(sanitize_file_name(".."), "download.bin");
        assert_eq!(sanitize_file_name("."), "download.bin");
        assert_eq!(compute_parent_remote_path(r"C:\Users\ReiKa"), r"C:\Users");
        assert_eq!(compute_parent_remote_path(r"C:\Users"), r"C:\");
        assert_eq!(compute_parent_remote_path(r"C:\"), "");
        assert_eq!(
            build_relay_session_url("wss://stormgamesworld.ru/prefix/connect-relay", "tok1", "initiator"),
            "wss://stormgamesworld.ru/prefix/session/tok1?role=initiator"
        );

        let wol = build_wol_magic_packet("AA:BB:CC:DD:EE:FF").unwrap();
        assert_eq!(&wol[0..6], &[0xFF; 6]);
        assert_eq!(&wol[6..12], &[0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF]);
    }

    #[test]
    fn tile_delta_encoder_and_atomic_packets_roundtrip() {
        let w = 256usize;
        let h = 128usize;
        let mut frame = CapturedFrame {
            width: w,
            height: h,
            stride: w * 4,
            bgra: vec![40u8; w * h * 4],
        };
        let mut enc = TileDeltaEncoder::new();
        let upd1 = enc.encode(&frame, 70, true, 0).unwrap();
        assert!(upd1.is_full_frame);
        let wire = serialize_video_update(&upd1);
        let dec = deserialize_video_update(&wire, true).unwrap();
        assert_eq!(dec.frame_width, 256);
        assert_eq!(dec.frame_height, 128);
        assert_eq!(dec.rects.len(), 1);

        // Identical frame -> None (0 dirty tiles)
        assert!(enc.encode(&frame, 70, false, 0).is_none());

        // Mutate 1 single 64x64 tile -> partial delta update
        for y in 0..32 {
            for x in 0..32 {
                let off = (y * w + x) * 4;
                frame.bgra[off] = 240;
                frame.bgra[off + 1] = 120;
                frame.bgra[off + 2] = 60;
            }
        }
        let upd2 = enc.encode(&frame, 70, false, 0).unwrap();
        assert!(!upd2.is_full_frame);
        assert!(upd2.tile_savings_percent > 50.0);

        // Atomic packets for MQTT-WSS
        enc.reset();
        let atomic = enc.encode_atomic_packets(&frame, 60, true, 0, 10_500);
        assert!(!atomic.is_empty());
        for p in &atomic {
            let bytes = serialize_video_update(p);
            assert!(bytes.len() <= 10_500);
        }
    }
}
