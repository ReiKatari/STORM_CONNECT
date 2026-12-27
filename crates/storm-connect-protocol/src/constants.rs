//! Wire-level constants and enums matching STORM CONNECT SCON v1 across Rust, C# and Android.

pub const PROTOCOL_VERSION: u8 = 1;
pub const MAGIC: u32 = 0x4E4F_4353; // "SCON" in little-endian
pub const WIRE_HEADER_BYTES: usize = 11; // [4B Magic][1B Ver][1B Type][1B Flags][4B Len]

pub const FLAG_COMPRESSED: u8 = 0x01;
pub const FLAG_ENCRYPTED: u8 = 0x02;

pub const DEFAULT_DIRECT_PORT: u16 = 7440;
pub const DEFAULT_RELAY_PORT: u16 = 7443;
pub const DEFAULT_UDP_SIGNAL_PORT: u16 = 7444;
pub const DEFAULT_LAN_DISCOVERY_PORT: u16 = 7445;

pub const TILE_SIZE: usize = 64;
pub const FILE_CHUNK_SIZE: usize = 256 * 1024; // 256 KiB
pub const MAX_PACKET_PAYLOAD_BYTES: usize = 32 * 1024 * 1024; // 32 MiB

pub const DEFAULT_RELAY_URL: &str = "wss://stormgamesworld.ru/connect-relay";

pub const PUBLIC_MQTT_BROKERS: &[&str] = &[
    "wss://test.mosquitto.org:8081/mqtt",
    "wss://broker.hivemq.com:8884/mqtt",
];

#[repr(u8)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum PacketType {
    Hello = 1,
    KeyExchange = 2,
    AuthRequest = 3,
    AuthResponse = 4,
    ConsentRequest = 5,
    ConsentDecision = 6,
    MonitorList = 7,
    MonitorSelect = 8,
    VideoFrameFull = 9,
    VideoFrameTiles = 10,
    CursorUpdate = 11,
    InputMouse = 12,
    InputKeyboard = 13,
    ClipboardData = 14,
    FileListReq = 15,
    FileListResp = 16,
    FileTransferInit = 17,
    FileTransferChunk = 18,
    FileTransferAck = 19,
    FileOperationReq = 20,
    FileOperationResp = 21,
    AudioFrame = 22,
    ChatMessage = 23,
    Ping = 24,
    Pong = 25,
    SessionAction = 26,
    RelayRegister = 27,
    RelayRegistered = 28,
    RelayConnect = 29,
    RelayPaired = 30,
    RelayError = 31,
    UdpPunchEndpoint = 32,
    Disconnect = 33,
}

impl PacketType {
    pub fn from_u8(v: u8) -> Option<Self> {
        match v {
            1 => Some(Self::Hello),
            2 => Some(Self::KeyExchange),
            3 => Some(Self::AuthRequest),
            4 => Some(Self::AuthResponse),
            5 => Some(Self::ConsentRequest),
            6 => Some(Self::ConsentDecision),
            7 => Some(Self::MonitorList),
            8 => Some(Self::MonitorSelect),
            9 => Some(Self::VideoFrameFull),
            10 => Some(Self::VideoFrameTiles),
            11 => Some(Self::CursorUpdate),
            12 => Some(Self::InputMouse),
            13 => Some(Self::InputKeyboard),
            14 => Some(Self::ClipboardData),
            15 => Some(Self::FileListReq),
            16 => Some(Self::FileListResp),
            17 => Some(Self::FileTransferInit),
            18 => Some(Self::FileTransferChunk),
            19 => Some(Self::FileTransferAck),
            20 => Some(Self::FileOperationReq),
            21 => Some(Self::FileOperationResp),
            22 => Some(Self::AudioFrame),
            23 => Some(Self::ChatMessage),
            24 => Some(Self::Ping),
            25 => Some(Self::Pong),
            26 => Some(Self::SessionAction),
            27 => Some(Self::RelayRegister),
            28 => Some(Self::RelayRegistered),
            29 => Some(Self::RelayConnect),
            30 => Some(Self::RelayPaired),
            31 => Some(Self::RelayError),
            32 => Some(Self::UdpPunchEndpoint),
            33 => Some(Self::Disconnect),
            _ => None,
        }
    }
}

#[repr(u8)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, serde::Serialize, serde::Deserialize)]
pub enum ConnectionMode {
    LanDirect = 0,
    DirectIp = 1,
    P2pUdp = 2,
    WssRelay = 3,
}

impl ConnectionMode {
    pub fn as_label(self) -> &'static str {
        match self {
            Self::LanDirect => "LanDirect",
            Self::DirectIp => "DirectIp",
            Self::P2pUdp => "P2pUdp",
            Self::WssRelay => "WssRelay",
        }
    }
}

#[repr(u8)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AuthMode {
    PinOrConsent = 0,
    UnattendedPassword = 1,
}

impl AuthMode {
    pub fn from_u8(v: u8) -> Self {
        match v {
            1 => Self::UnattendedPassword,
            _ => Self::PinOrConsent,
        }
    }
}

#[repr(u8)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SystemActionKind {
    CtrlAltDelHint = 1,
    LockWorkstation = 2,
    OpenTaskManager = 3,
    OpenRunDialog = 4,
    SendWinKey = 5,
    SendAltTab = 6,
    SendPrintScreen = 7,
    RequestKeyFrame = 8,
    MoveWindowNextMonitor = 9,
    MoveWindowPrevMonitor = 10,
    EnableAudio = 11,
    DisableAudio = 12,
}

impl SystemActionKind {
    pub fn from_u8(v: u8) -> Option<Self> {
        match v {
            1 => Some(Self::CtrlAltDelHint),
            2 => Some(Self::LockWorkstation),
            3 => Some(Self::OpenTaskManager),
            4 => Some(Self::OpenRunDialog),
            5 => Some(Self::SendWinKey),
            6 => Some(Self::SendAltTab),
            7 => Some(Self::SendPrintScreen),
            8 => Some(Self::RequestKeyFrame),
            9 => Some(Self::MoveWindowNextMonitor),
            10 => Some(Self::MoveWindowPrevMonitor),
            11 => Some(Self::EnableAudio),
            12 => Some(Self::DisableAudio),
            _ => None,
        }
    }
}

#[repr(u8)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum FileOpKind {
    CreateDirectory = 1,
    DeletePath = 2,
    RenamePath = 3,
}

impl FileOpKind {
    pub fn from_u8(v: u8) -> Option<Self> {
        match v {
            1 => Some(Self::CreateDirectory),
            2 => Some(Self::DeletePath),
            3 => Some(Self::RenamePath),
            _ => None,
        }
    }
}
