using System.Globalization;
using StormConnect.Protocol;

namespace StormConnect.Desktop.Services;

public sealed record LanguageOption(string Code, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Complete 16-language STORM Ecosystem localization service with RTL and OS auto-detection.
/// Strictly uses ASCII hyphen '-' and canonical alphabetical endonyms without prefixes.
/// </summary>
public static class LocalizationService
{
    public static readonly IReadOnlyList<LanguageOption> Languages =
    [
        new("de", "Deutsch"),
        new("en", "English"),
        new("es", "Español"),
        new("fr", "Français"),
        new("it", "Italiano"),
        new("pt-BR", "Português (Brasil)"),
        new("vi", "Tiếng Việt"),
        new("be", "Беларуская"),
        new("ru", "Русский"),
        new("uk", "Українська"),
        new("ur", "اردو"),
        new("ar", "العربية"),
        new("hi", "हिन्दी"),
        new("bn", "বাংলা"),
        new("ja", "日本語"),
        new("zh", "简体中文"),
    ];

    public static string ConfiguredLanguage { get; private set; } = "auto";
    public static string CurrentLanguage { get; private set; } = DetectSystemLanguage();

    public static event Action? LanguageChanged;

    public static bool IsRtl(string? code = null) => (code ?? CurrentLanguage) is "ar" or "ur";

    public static string MapCultureToLanguageCode(CultureInfo? culture)
    {
        if (culture is null) return "en";
        string name = culture.Name.ToLowerInvariant();
        if (name.StartsWith("pt")) return "pt-BR";
        if (name.StartsWith("zh")) return "zh";
        if (name.StartsWith("be")) return "be";
        if (name.StartsWith("uk")) return "uk";
        if (name.StartsWith("vi")) return "vi";
        if (name.StartsWith("ur")) return "ur";
        if (name.StartsWith("ar")) return "ar";
        if (name.StartsWith("bn")) return "bn";
        var two = culture.TwoLetterISOLanguageName.ToLowerInvariant();
        return Languages.Any(l => l.Code == two) ? two : "en";
    }

    public static string DetectSystemLanguage()
    {
        var c1 = MapCultureToLanguageCode(CultureInfo.CurrentUICulture);
        if (c1 != "en" || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase))
            return c1;
        return MapCultureToLanguageCode(CultureInfo.InstalledUICulture);
    }

    public static string GetEndonym(string code)
    {
        return Languages.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))?.DisplayName
               ?? "English";
    }

    public static void SetLanguage(string codeOrAuto)
    {
        if (string.IsNullOrWhiteSpace(codeOrAuto) || string.Equals(codeOrAuto, "auto", StringComparison.OrdinalIgnoreCase))
        {
            ConfiguredLanguage = "auto";
            CurrentLanguage = DetectSystemLanguage();
        }
        else
        {
            string normalized = string.Equals(codeOrAuto, "pt", StringComparison.OrdinalIgnoreCase) ? "pt-BR" : codeOrAuto;
            string target = Languages.Any(l => string.Equals(l.Code, normalized, StringComparison.OrdinalIgnoreCase))
                ? Languages.First(l => string.Equals(l.Code, normalized, StringComparison.OrdinalIgnoreCase)).Code
                : "en";
            ConfiguredLanguage = target;
            CurrentLanguage = target;
        }
        LanguageChanged?.Invoke();
    }

    public static string T(string key)
    {
        if (Strings.TryGetValue(CurrentLanguage, out var dict) && dict.TryGetValue(key, out var val))
            return val;
        if (Strings["en"].TryGetValue(key, out var enVal))
            return enVal;
        return key;
    }

    public static string LocalizeMode(ConnectionMode mode) => mode switch
    {
        ConnectionMode.LanDirect => T("ModeLanDirect"),
        ConnectionMode.DirectIp => T("ModeDirectIp"),
        ConnectionMode.P2pUdp => T("ModeP2pUdp"),
        ConnectionMode.WssRelay => T("ModeWssRelay"),
        _ => mode.ToString()
    };

    public static string LocalizeMode(string rawMode) => rawMode switch
    {
        "LanDirect" => T("ModeLanDirect"),
        "DirectIp" => T("ModeDirectIp"),
        "P2pUdp" => T("ModeP2pUdp"),
        "WssRelay" => T("ModeWssRelay"),
        _ => rawMode
    };

    public static string LocalizeAuditAction(string rawAction) => rawAction switch
    {
        "Outgoing Connected" or "OutgoingConnected" => T("AuditOutgoingConnected"),
        "Incoming Connected" or "IncomingConnected" => T("AuditIncomingConnected"),
        _ => rawAction
    };

    public static IEnumerable<KeyValuePair<string, string>> GetAllStringsForLanguage(string lang)
    {
        return Strings.TryGetValue(lang, out var dict) ? dict : Strings["en"];
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Strings = BuildStrings();

    private static Dictionary<string, Dictionary<string, string>> BuildStrings()
    {
        var l_de = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Schneller Multi-Monitor-Fernzugriff, Dateitransfer & Direktverbindung ohne Server",
            ["NavDashboard"] = "Verbinden",
            ["NavViewer"] = "Fernsitzung",
            ["NavFiles"] = "Dateimanager",
            ["NavAddressBook"] = "Adressbuch",
            ["NavNetwork"] = "Netzwerk & Relay",
            ["NavSettings"] = "Einstellungen & Schutz",
            ["MyStormId"] = "IHRE STORM ID",
            ["CopyId"] = "ID kopieren",
            ["CopyInvite"] = "Einladungscode kopieren",
            ["Copied"] = "Kopiert!",
            ["OneTimePin"] = "EINMAL-PIN",
            ["RefreshPin"] = "PIN erneuern",
            ["IncomingStatus"] = "Eingehender Zugriff",
            ["EnableUnattendedLogin"] = "Anmeldung mit festem Passwort aktivieren",
            ["UnattendedSetBadge"] = "Festes Passwort gespeichert",
            ["UnattendedNotSetBadge"] = "Kein Passwort festgelegt",
            ["RelayOnline"] = "Serverlos / Relay aktiv",
            ["RelayOffline"] = "Direktmodus LAN / IPv6 bereit",
            ["ActiveIncoming"] = "Aktive Gäste",
            ["QuickConnectTitle"] = "MIT ENTFERNTEM GERAT VERBINDEN",
            ["TargetPlaceholder"] = "STORM ID, IP:Port, [IPv6]:Port oder SC1-... Einladungscode",
            ["ConnectBtn"] = "Verbinden",
            ["DisconnectBtn"] = "Trennen",
            ["ConnMethodLabel"] = "Verbindungsmethode",
            ["MethodAuto"] = "Automatisch (LAN -> Direkt -> Relay)",
            ["MethodDirect"] = "Direkt LAN / VPN / IP (Ohne Server)",
            ["MethodInvite"] = "Einladungscode (SC1-... Ohne Server)",
            ["MethodRelay"] = "Cloud- / Lokales Relay (WSS)",
            ["StatusReady"] = "Bereit. Geben Sie eine 9-stellige STORM ID, IP:Port, IPv6 oder SC1-... ein.",
            ["StatusConnectingDirect"] = "Direktverbindung wird hergestellt (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Verbindung uber LAN Direct...",
            ["StatusConnectingInvite"] = "Verbindung uber Einladungscode...",
            ["StatusConnectingRelay"] = "Verbindung uber STORM CONNECT Relay...",
            ["StatusWaitingConsent"] = "Warte auf Bestätigung...",
            ["StatusDeclinedByHost"] = "Verbindung vom Remote-Benutzer abgelehnt.",
            ["StatusConnectedSimple"] = "Verbunden",
            ["StatusIncomingDisabled"] = "Eingehende Verbindungen sind auf dem Host deaktiviert.",
            ["StatusMissingChallenge"] = "Authentifizierungsanfrage vom Host fehlt.",
            ["StatusInvalidChallenge"] = "Ungultige Authentifizierungsanfrage.",
            ["StatusClosedBeforeAuth"] = "Verbindung vor Autorisierung geschlossen.",
            ["StatusInvalidAuthResp"] = "Ungultige Autorisierungsantwort.",
            ["StatusWrongPinOrPwd"] = "Falscher PIN oder falsches Passwort. Erneut versuchen oder Host-Bestatigung abwarten.",
            ["StatusWaitingVideo"] = "Verbunden. Bildschirmbild wird geladen...",
            ["StatusRelayTimeout"] = "Zeituberschreitung bei Relay-Kopplung.",
            ["StatusSessionClosed"] = "Sitzung beendet",
            ["StatusConnectedTo"] = "Verbunden mit {0}",
            ["StatusConnected"] = "Verbunden",
            ["StatusDisconnected"] = "Getrennt",
            ["StatusConnFailed"] = "Verbindungsfehler",
            ["StatusPeerNoResponse"] = "Gegenstelle antwortet nicht (offline oder nicht erreichbar).",
            ["StatusConnectFirst"] = "Stellen Sie zuerst eine Verbindung her, um Dateien zu senden.",
            ["StatusWolSent"] = "Wake-on-LAN-Paket gesendet an",
            ["StatusPwdSaved"] = "Festes Passwort gespeichert (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Festes Passwort geloscht.",
            ["StatusSavedShot"] = "Bildschirmfoto gespeichert",
            ["ServerlessCardTitle"] = "DIREKTER ZUGRIFF OHNE SERVER (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "NAT / UPnP aktualisieren",
            ["NotAvailable"] = "Nicht verfugbar",
            ["LanDevicesTitle"] = "IM LOKALEN NETZWERK GEFUNDENE GERATE (LAN)",
            ["NoLanDevices"] = "Suche nach STORM CONNECT Geraten im LAN...",
            ["LiveTelemetry"] = "ECHTZEIT-TELEMETRIE",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbit/s",
            ["LabelDelta"] = "Delta",
            ["LabelRtt"] = "Ping",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Monitor: Keine aktive Sitzung",
            ["MonitorDisplay"] = "Monitor {0} ({1}x{2})",
            ["SelectMonitor"] = "Monitor",
            ["AllMonitors"] = "Alle Monitore ({0}x{1})",
            ["AllMonitorsShort"] = "Alle Monitore",
            ["BtnMoveWindow"] = "Fenster verschieben",
            ["TipMoveWindow"] = "Aktives Fenster auf den nachsten Monitor verschieben",
            ["Qual90"] = "90% Ultra",
            ["Qual75"] = "75% Ausgewogen",
            ["Qual55"] = "55% Schnell",
            ["Qual35"] = "35% Sparmodus",
            ["AudioToggle"] = "Ton",
            ["StateOn"] = "Ein",
            ["StateOff"] = "Aus",
            ["Fullscreen"] = "Vollbild",
            ["CtrlAltDel"] = "Task-Manager",
            ["LockRemote"] = "Sperren",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Schnappschuss",
            ["Chat"] = "Sitzungschat",
            ["ViewerIdle"] = "Bereit",
            ["NoActiveSession"] = "Keine aktive Fernsitzung. Verbinden Sie sich im Dashboard oder Adressbuch.",
            ["DropFilesHint"] = "Dateien direkt auf den Bildschirm ziehen zum Hochladen",
            ["LocalFiles"] = "LOKALER COMPUTER",
            ["RemoteFiles"] = "ENTFERNTER COMPUTER",
            ["UpFolder"] = "Hoch",
            ["Refresh"] = "Aktualisieren",
            ["Upload"] = "Hochladen",
            ["Download"] = "Herunterladen",
            ["NewFolder"] = "Neuer Ordner",
            ["Delete"] = "Loschen",
            ["FileReady"] = "Bereit fur Dateitransfer (Drag & Drop aktiv)",
            ["FileUploading"] = "Senden",
            ["FileDownloading"] = "Herunterladen",
            ["FileError"] = "Fehler",
            ["ColName"] = "NAME",
            ["ColSize"] = "GROSSE",
            ["ColModified"] = "GEANDERT",
            ["ColType"] = "TYP",
            ["ColAlias"] = "GERATENAME",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Host / IP-Adresse",
            ["ColGroup"] = "GRUPPE",
            ["ColMac"] = "MAC-Adresse (WOL)",
            ["ColAuth"] = "ZUGANG",
            ["ColActions"] = "AKTIONEN",
            ["AuthSavedPwd"] = "Passwort gespeichert",
            ["AuthPinOnly"] = "PIN / Anfrage",
            ["DefaultGroup"] = "Arbeitsplatze",
            ["DefaultDeviceName"] = "Gerät",
            ["AddDevice"] = "Gerat hinzufugen",
            ["WakeOnLan"] = "Wecken",
            ["DeleteBtn"] = "Loschen",
            ["HintAlias"] = "Geratename",
            ["HintStormId"] = "STORM ID (9 Ziffern)",
            ["HintHost"] = "Host / IP / SC1-Code",
            ["HintMac"] = "MAC-Adresse (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Gruppe",
            ["AddDevicePwdLabel"] = "Festes Zugangspasswort (optional, Anmeldung ohne PIN)",
            ["RelayServerUrl"] = "STORM CONNECT Relay-URL (WSS)",
            ["DirectTcpPort"] = "Direkter LAN / TCP-Port",
            ["EnableRelay"] = "Cloud-Relay-Fallback aktivieren",
            ["SaveNetworkBtn"] = "Netzwerk speichern",
            ["EmbeddedRelay"] = "Integrierten Team-Relay-Hub auf diesem PC starten",
            ["StartHub"] = "Hub starten",
            ["StopHub"] = "Hub stoppen",
            ["HubStopped"] = "Gestoppt",
            ["HubListening"] = "Aktiv auf",
            ["DeployNote"] = "Nutzen Sie deploy/ (Docker / systemd / Nginx) fur Ihren eigenen Server.",
            ["UnattendedPwd"] = "Passwort fur unbeaufsichtigten Zugriff",
            ["SavePassword"] = "Passwort speichern",
            ["ClearPassword"] = "Loschen",
            ["PermControl"] = "Maus- und Tastatursteuerung erlauben",
            ["PermClipboard"] = "Zwischenablage synchronisieren",
            ["PermFiles"] = "Dateiubertragung erlauben",
            ["PermAudio"] = "Audio-Streaming erlauben",
            ["PermSystem"] = "Systembefehle erlauben (Sperren / Task-Manager)",
            ["UiScale"] = "Oberflachenskalierung",
            ["AuditLogTitle"] = "SICHERHEITS- UND VERBINDUNGSPROTOKOLL",
            ["ColTime"] = "DATUM & UHRZEIT",
            ["ColPeer"] = "GERAT",
            ["ColMode"] = "KANAL",
            ["ColEvent"] = "EREIGNIS",
            ["AuditOutgoingConnected"] = "Ausgehende Verbindung hergestellt",
            ["AuditIncomingConnected"] = "Eingehende Verbindung akzeptiert",
            ["ModeLanDirect"] = "LAN Direkt",
            ["ModeDirectIp"] = "Direkt-IP",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P Direkt",
            ["CheckUpdates"] = "Nach Updates suchen",
            ["About"] = "Über das Programm",
            ["TipLang"] = "Sprache der Oberflache",
            ["TipTheme"] = "Farbthema dynamisch wechseln",
            ["TipAccent"] = "Akzentfarbe dynamisch wechseln",
            ["TipFont"] = "Schriftart dynamisch wechseln",
            ["TipUpdates"] = "Auf Updates prufen",
            ["TipAbout"] = "Uber STORM CONNECT",
            ["ConsentTitle"] = "EINGEHENDE VERBINDUNGSANFRAGE",
            ["ConsentPermControl"] = "Maus- und Tastatursteuerung erlauben",
            ["ConsentPermClipboard"] = "Zwischenablage erlauben",
            ["ConsentPermFiles"] = "Dateiubertragung erlauben",
            ["ConsentPermAudio"] = "Ton erlauben",
            ["AcceptFull"] = "Vollzugriff erlauben",
            ["AcceptView"] = "Nur Ansicht",
            ["Decline"] = "Ablehnen",
            ["AuthPromptTitle"] = "REMOTE-AUTHENTIFIZIERUNG",
            ["AuthPromptMsg"] = "PIN oder festes Passwort eingeben (leer fur manuelle Anfrage):",
            ["RememberConnectionChk"] = "Verbindung und Passwort speichern (ohne PIN)",
            ["RememberAliasHint"] = "Verbindungsname (Adressbuch)",
            ["Ok"] = "OK",
            ["Cancel"] = "Abbrechen",
            ["Close"] = "Schliessen",
            ["UpdateAvailableTitle"] = "UPDATE VERFUGBAR",
            ["UpdateBtn"] = "Aktualisieren",
            ["LaterBtn"] = "Später",
            ["UpToDateMsg"] = "Sie verwenden die neueste Version",
            ["UpdateNewAvailable"] = "Neue Version verfugbar.",
            ["AboutDesc"] = "Schneller Fernzugriff, Multi-Monitor-DXGI-Streaming, Dateimanager, Ton, Zwischenablage, Wake-on-LAN, Direktverbindungen ohne Server und eigener verschlusselter Relay-Dienst.",
            ["TrayRestore"] = "STORM CONNECT offnen",
            ["TrayAbout"] = "Uber",
            ["TrayExit"] = "Beenden",
            ["AutoOsLang"] = "Automatisch (System)",
            ["NavGuide"] = "Anleitung",
            ["TipToggleSidebar"] = "Seitenleiste umschalten",
            ["SasFingerprintLabel"] = "Sicherheitscode (SAS)",
            ["SubTabAppearance"] = "Darstellung",
            ["SubTabSecurity"] = "Sicherheit",
            ["SubTabAbout"] = "Über",
            ["AboutKpiVersion"] = "Version",
            ["AboutKpiPlatform"] = "Plattform",
            ["AboutKpiProtocol"] = "Protokoll",
            ["AboutKpiMode"] = "Modus",
            ["AboutKpiEngine"] = "Engine",
            ["AboutKpiAccess"] = "Zugriff",
            ["AboutModeInstalled"] = "Installiert",
            ["AboutModePortable"] = "Portabel",
            ["AboutAccessAdmin"] = "Administrator",
            ["AboutAccessUser"] = "Benutzer",
            ["AboutAckTitle"] = "Danksagungen & Ökosystem",
            ["AboutAckBody"] = "Erstellt mit .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay und dem Designsystem STORM HYPER VELVET.",
            ["GuideTitle"] = "KURZANLEITUNG",
            ["GuideQuickTitle"] = "1. Schnelle Verbindung",
            ["GuideQuickBody"] = "Geben Sie eine 9-stellige STORM ID, IP:Port, [IPv6]:Port oder einen SC1-... Einladungscode ein. LAN-Geräte erscheinen automatisch.",
            ["GuideAuthTitle"] = "2. Sicherheit & SAS-Code",
            ["GuideAuthBody"] = "Alle Sitzungen nutzen ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Vergleichen Sie den SAS-Code auf beiden Geräten.",
            ["GuideFilesTitle"] = "3. Dateimanager & Drag-and-Drop",
            ["GuideFilesBody"] = "Nutzen Sie den Zweifenster-Dateimanager oder ziehen Sie Dateien direkt auf den Remote-Bildschirm (SHA-256).",
            ["GuideRelayTitle"] = "4. Eigener Relay-Hub",
            ["GuideRelayBody"] = "Starten Sie einen lokalen Hub per Klick oder nutzen Sie deploy/ (Docker / systemd / Nginx).",
            ["GuideAndroidTitle"] = "5. Android-Client",
            ["GuideAndroidBody"] = "Mobile Steuerung mit Pinch-Zoom, Monitorwechsel, Downloads und Auto-Update.",
            ["FooterReady"] = "Bereit",
            ["AppearanceNote"] = "Nutzen Sie die Auswahlfelder in der Kopfzeile für Sprache (16 + Auto), Design (9), Akzent (13) und Schriftart (11).",
            ["SubTabSystem"] = "System",
            ["SubTabBackup"] = "Datensicherung",
            ["AppearancePreviewTitle"] = "LIVE-VORSCHAU DES DESIGNS",
            ["AppearancePreviewHint"] = "Feine 1px-Facettenrahmen, fette Feldnamen, harmonische Schaltflächen und mehrfarbige Symbole.",
            ["PreviewPrimaryBtn"] = "Hauptaktion",
            ["PreviewEmeraldBtn"] = "Bestätigen",
            ["PreviewAmberBtn"] = "Hinweis",
            ["PreviewDangerBtn"] = "Trennen",
            ["ScaleAuto"] = "Automatisch (100%)",
            ["ReducedMotionLabel"] = "Bewegungen reduzieren (Animationen deaktivieren)",
            ["SystemGeneralTitle"] = "ALLGEMEINES STORM-ÖKOSYSTEM",
            ["SystemAppTitle"] = "STORM CONNECT SICHERHEIT & ZUGRIFF",
            ["CloseToTrayLabel"] = "Beim Schließen [X] in den Infobereich minimieren",
            ["StartMinimizedLabel"] = "Minimiert im Infobereich starten",
            ["SyncEcoProfileLabel"] = "Design, Akzent, Schriftart, Sprache und Skalierung synchronisieren",
            ["AutoUpdateIntervalLabel"] = "Intervall der Update-Prüfung (Stunden)",
            ["OpenDataFolderBtn"] = "Datenordner öffnen",
            ["BackupOverviewTitle"] = "KONFIGURATIONSSICHERUNG",
            ["BackupOverviewDesc"] = "Exportieren oder importieren Sie STORM CONNECT-Einstellungen als JSON. Gerätegebundene Passwörter werden ausgeschlossen.",
            ["BackupLayersTitle"] = "ENTHALTENE DATENEBENEN",
            ["BackupIncludeBook"] = "Adressbuch-Einträge (ohne gespeicherte Passwörter)",
            ["BackupIncludeAudit"] = "Sitzungs-Prüfprotokoll",
            ["BackupExportBtn"] = "Sicherung exportieren",
            ["BackupImportBtn"] = "Sicherung importieren",
            ["BackupSyncEcoNowBtn"] = "Ökosystem-Profil synchronisieren",
            ["BackupExportedOk"] = "Sicherung erfolgreich exportiert.",
            ["BackupImportedOk"] = "Sicherung importiert und angewendet.",
            ["BackupImportFailed"] = "Fehler beim Importieren der Sicherungsdatei.",
            ["EcoProfileSyncedOk"] = "Mit dem STORM-Ökosystem-Profil synchronisiert.",
            ["GuideSearchPlaceholder"] = "Anleitung durchsuchen...",
            ["GuideNoMatches"] = "Keine Abschnitte für Ihre Suche gefunden.",
            ["DeleteLabel"] = "Löschen",
            ["SendLabel"] = "Senden",
            ["FooterCenterReady"] = "E2EE bereit",
        };

        var l_en = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "High-Speed Multi-Monitor Remote Desktop, File Transfer & Serverless Relay Suite",
            ["NavDashboard"] = "Connect",
            ["NavViewer"] = "Remote Session",
            ["NavFiles"] = "File Manager",
            ["NavAddressBook"] = "Address Book",
            ["NavNetwork"] = "Network & Relay",
            ["NavSettings"] = "Settings & Security",
            ["MyStormId"] = "YOUR STORM ID",
            ["CopyId"] = "Copy ID",
            ["CopyInvite"] = "Copy Invite Code",
            ["Copied"] = "Copied!",
            ["OneTimePin"] = "ONE-TIME PIN",
            ["RefreshPin"] = "Refresh PIN",
            ["IncomingStatus"] = "Incoming Access",
            ["EnableUnattendedLogin"] = "Enable password login",
            ["UnattendedSetBadge"] = "Permanent password configured",
            ["UnattendedNotSetBadge"] = "Password not set",
            ["RelayOnline"] = "Serverless Mesh / Relay Online",
            ["RelayOffline"] = "Direct LAN / IPv6 Ready",
            ["ActiveIncoming"] = "Active Guests",
            ["QuickConnectTitle"] = "CONNECT TO REMOTE DEVICE",
            ["TargetPlaceholder"] = "Enter STORM ID, IP:Port, [IPv6]:Port or SC1-... Invite Code",
            ["ConnectBtn"] = "Connect",
            ["DisconnectBtn"] = "Disconnect",
            ["ConnMethodLabel"] = "Connection Method",
            ["MethodAuto"] = "Auto (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Direct LAN / VPN / IP (No Server)",
            ["MethodInvite"] = "Direct Invite Code (SC1-... Serverless)",
            ["MethodRelay"] = "Cloud / Local Relay (WSS)",
            ["StatusReady"] = "Ready. Enter a 9-digit STORM ID, IP:Port, IPv6, or SC1-... Invite Code.",
            ["StatusConnectingDirect"] = "Connecting directly (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Connecting via LAN Direct...",
            ["StatusConnectingInvite"] = "Connecting via Serverless Invite Code...",
            ["StatusConnectingRelay"] = "Connecting via STORM CONNECT Relay...",
            ["StatusWaitingConsent"] = "Waiting for remote user approval...",
            ["StatusDeclinedByHost"] = "Connection declined by remote user.",
            ["StatusConnectedSimple"] = "Connected",
            ["StatusIncomingDisabled"] = "Incoming connections are disabled on remote host.",
            ["StatusMissingChallenge"] = "Missing authentication challenge from host.",
            ["StatusInvalidChallenge"] = "Invalid authentication challenge.",
            ["StatusClosedBeforeAuth"] = "Connection closed before authorization.",
            ["StatusInvalidAuthResp"] = "Invalid authorization response.",
            ["StatusWrongPinOrPwd"] = "Incorrect PIN or password. Try again or wait for host confirmation.",
            ["StatusWaitingVideo"] = "Connected. Loading remote screen image...",
            ["StatusRelayTimeout"] = "Relay pairing timed out.",
            ["StatusSessionClosed"] = "Session closed",
            ["StatusConnectedTo"] = "Connected to {0}",
            ["StatusConnected"] = "Connected",
            ["StatusDisconnected"] = "Disconnected",
            ["StatusConnFailed"] = "Connection failed",
            ["StatusPeerNoResponse"] = "Remote device did not respond (offline or unreachable).",
            ["StatusConnectFirst"] = "Connect to a remote device first to transfer dropped files.",
            ["StatusWolSent"] = "Wake-on-LAN magic packet sent",
            ["StatusPwdSaved"] = "Unattended password saved (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Unattended password cleared.",
            ["StatusSavedShot"] = "Saved screenshot",
            ["ServerlessCardTitle"] = "DIRECT SERVERLESS ACCESS (NO SERVER REQUIRED)",
            ["RefreshNetMap"] = "Refresh NAT / UPnP",
            ["NotAvailable"] = "Unavailable",
            ["LanDevicesTitle"] = "DISCOVERED ON LOCAL NETWORK (LAN)",
            ["NoLanDevices"] = "Scanning local network for STORM CONNECT devices...",
            ["LiveTelemetry"] = "LIVE PERFORMANCE TELEMETRY",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "Delta",
            ["LabelRtt"] = "RTT",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Monitor: No active session",
            ["MonitorDisplay"] = "Monitor {0} ({1}x{2})",
            ["SelectMonitor"] = "Monitor",
            ["AllMonitors"] = "All Monitors ({0}x{1})",
            ["AllMonitorsShort"] = "All Monitors",
            ["BtnMoveWindow"] = "Move Window to Monitor",
            ["TipMoveWindow"] = "Move the active remote window to the next monitor",
            ["Qual90"] = "90% Ultra",
            ["Qual75"] = "75% Balanced",
            ["Qual55"] = "55% Fast",
            ["Qual35"] = "35% Low Bandwidth",
            ["AudioToggle"] = "Audio",
            ["StateOn"] = "Enabled",
            ["StateOff"] = "Disabled",
            ["Fullscreen"] = "Fullscreen",
            ["CtrlAltDel"] = "Task Manager",
            ["LockRemote"] = "Lock PC",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Screenshot",
            ["Chat"] = "Session Chat",
            ["ViewerIdle"] = "Idle",
            ["NoActiveSession"] = "No active remote session. Connect from the Dashboard or Address Book.",
            ["DropFilesHint"] = "Drag & Drop files onto the remote screen to upload immediately",
            ["LocalFiles"] = "LOCAL COMPUTER",
            ["RemoteFiles"] = "REMOTE COMPUTER",
            ["UpFolder"] = "Up",
            ["Refresh"] = "Refresh",
            ["Upload"] = "Upload",
            ["Download"] = "Download",
            ["NewFolder"] = "New Folder",
            ["Delete"] = "Delete",
            ["FileReady"] = "Ready for file transfer (Drag & Drop supported)",
            ["FileUploading"] = "Uploading",
            ["FileDownloading"] = "Downloading",
            ["FileError"] = "Error",
            ["ColName"] = "NAME",
            ["ColSize"] = "SIZE",
            ["ColModified"] = "MODIFIED",
            ["ColType"] = "TYPE",
            ["ColAlias"] = "DEVICE NAME",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Host / IP Address",
            ["ColGroup"] = "GROUP",
            ["ColMac"] = "MAC Address (WOL)",
            ["ColAuth"] = "ACCESS",
            ["ColActions"] = "ACTIONS",
            ["AuthSavedPwd"] = "Saved password",
            ["AuthPinOnly"] = "PIN / Consent",
            ["DefaultGroup"] = "Workstations",
            ["DefaultDeviceName"] = "Remote PC",
            ["AddDevice"] = "Add Device",
            ["WakeOnLan"] = "Wake",
            ["DeleteBtn"] = "Delete",
            ["HintAlias"] = "Device Alias",
            ["HintStormId"] = "STORM ID (9 digits)",
            ["HintHost"] = "Host / IP / SC1 Invite Code",
            ["HintMac"] = "MAC Address (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Group",
            ["AddDevicePwdLabel"] = "Permanent access password (optional, auto-login without PIN)",
            ["RelayServerUrl"] = "STORM CONNECT Relay URL (WSS)",
            ["DirectTcpPort"] = "Direct LAN / TCP Port",
            ["EnableRelay"] = "Enable Cloud Relay Fallback",
            ["SaveNetworkBtn"] = "Save Network Settings",
            ["EmbeddedRelay"] = "Run Embedded Team Relay Hub on this PC",
            ["StartHub"] = "Start Local Hub",
            ["StopHub"] = "Stop Local Hub",
            ["HubStopped"] = "Stopped",
            ["HubListening"] = "Listening on",
            ["DeployNote"] = "Use the included deploy/ folder (Docker / systemd / Nginx) to host your private relay on any domain.",
            ["UnattendedPwd"] = "Unattended Access Password",
            ["SavePassword"] = "Save Password",
            ["ClearPassword"] = "Clear",
            ["PermControl"] = "Allow Mouse & Keyboard Control",
            ["PermClipboard"] = "Allow Two-Way Clipboard Sync",
            ["PermFiles"] = "Allow File Transfer",
            ["PermAudio"] = "Allow Audio Streaming",
            ["PermSystem"] = "Allow System Actions (Lock / Task Manager)",
            ["UiScale"] = "Interface Scale",
            ["AuditLogTitle"] = "SESSION AUDIT LOG",
            ["ColTime"] = "DATE & TIME",
            ["ColPeer"] = "PEER",
            ["ColMode"] = "MODE",
            ["ColEvent"] = "EVENT",
            ["AuditOutgoingConnected"] = "Outgoing connection established",
            ["AuditIncomingConnected"] = "Incoming connection accepted",
            ["ModeLanDirect"] = "LAN Direct",
            ["ModeDirectIp"] = "Direct IP",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P Direct",
            ["CheckUpdates"] = "Updates",
            ["About"] = "About",
            ["TipLang"] = "Interface language (all menus, tables and tooltips)",
            ["TipTheme"] = "Switch color theme dynamically",
            ["TipAccent"] = "Switch accent color dynamically",
            ["TipFont"] = "Switch interface font dynamically",
            ["TipUpdates"] = "Check STORM Portal and GitHub for updates",
            ["TipAbout"] = "About STORM CONNECT",
            ["ConsentTitle"] = "INCOMING CONNECTION REQUEST",
            ["ConsentPermControl"] = "Allow Mouse & Keyboard Control",
            ["ConsentPermClipboard"] = "Allow Clipboard Sync",
            ["ConsentPermFiles"] = "Allow File Transfer",
            ["ConsentPermAudio"] = "Allow Audio",
            ["AcceptFull"] = "Accept Full Control",
            ["AcceptView"] = "View Only",
            ["Decline"] = "Decline",
            ["AuthPromptTitle"] = "REMOTE AUTHENTICATION",
            ["AuthPromptMsg"] = "Enter PIN or Unattended Password (leave empty to request interactive approval):",
            ["RememberConnectionChk"] = "Save connection and password (login without PIN next time)",
            ["RememberAliasHint"] = "Connection name (Address Book)",
            ["Ok"] = "OK",
            ["Cancel"] = "Cancel",
            ["Close"] = "Close",
            ["UpdateAvailableTitle"] = "UPDATE AVAILABLE",
            ["UpdateBtn"] = "Update",
            ["LaterBtn"] = "Later",
            ["UpToDateMsg"] = "You have the latest version installed",
            ["UpdateNewAvailable"] = "New release available.",
            ["AboutDesc"] = "High-speed remote desktop, multi-monitor streaming, file manager, audio, clipboard sync, Wake-on-LAN, serverless UPnP/IPv6/STUN/Invite direct connections and self-hosted encrypted relay for the STORM ecosystem.",
            ["TrayRestore"] = "Open STORM CONNECT",
            ["TrayAbout"] = "About",
            ["TrayExit"] = "Exit",
            ["AutoOsLang"] = "System (Auto)",
            ["NavGuide"] = "Guide",
            ["TipToggleSidebar"] = "Toggle sidebar",
            ["SasFingerprintLabel"] = "Security Code (SAS)",
            ["SubTabAppearance"] = "Appearance",
            ["SubTabSecurity"] = "Security",
            ["SubTabAbout"] = "About",
            ["AboutKpiVersion"] = "Version",
            ["AboutKpiPlatform"] = "Platform",
            ["AboutKpiProtocol"] = "Protocol",
            ["AboutKpiMode"] = "Mode",
            ["AboutKpiEngine"] = "Engine",
            ["AboutKpiAccess"] = "Access",
            ["AboutModeInstalled"] = "Installed",
            ["AboutModePortable"] = "Portable",
            ["AboutAccessAdmin"] = "Administrator",
            ["AboutAccessUser"] = "User",
            ["AboutAckTitle"] = "Acknowledgments & Ecosystem",
            ["AboutAckBody"] = "Built with .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay and the STORM HYPER VELVET design system.",
            ["GuideTitle"] = "QUICK START GUIDE",
            ["GuideQuickTitle"] = "1. Fast Connection (LAN / IPv6 / Serverless Mesh)",
            ["GuideQuickBody"] = "Enter a 9-digit STORM ID, IP:Port, [IPv6]:Port, or an SC1-... Invite Code on the Connect tab. Devices on the same LAN appear automatically.",
            ["GuideAuthTitle"] = "2. Security, SAS Code & Dual Auth",
            ["GuideAuthBody"] = "Every session uses ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Compare the SAS code on both screens to verify there is no interception. Use a one-time PIN, interactive approval, or a DPAPI-protected permanent password.",
            ["GuideFilesTitle"] = "3. File Manager & Drag-and-Drop",
            ["GuideFilesBody"] = "Use the dual-pane File Manager or drag files straight onto the remote screen. Transfers stream in 256 KB chunks with SHA-256 verification.",
            ["GuideRelayTitle"] = "4. Embedded Hub & Self-Hosted Relay",
            ["GuideRelayBody"] = "Start a local team relay hub in one click on Network & Relay, or deploy your own TLS relay using Docker / systemd / Nginx from the deploy/ directory.",
            ["GuideAndroidTitle"] = "5. Android Mobile Client",
            ["GuideAndroidBody"] = "Connect from Android with pinch-to-zoom, monitor switching, file downloads to /storage/emulated/0/STORM CONNECT/downloads, and built-in auto-updates.",
            ["FooterReady"] = "Ready",
            ["AppearanceNote"] = "Use the top header selectors to switch language (16 + Auto), theme (9), accent (13), and font (11) live.",
            ["SubTabSystem"] = "System",
            ["SubTabBackup"] = "Backup",
            ["AppearancePreviewTitle"] = "LIVE APPEARANCE PREVIEW",
            ["AppearancePreviewHint"] = "Thin 1px faceted bevels, bold field labels, harmonized jewel buttons, and Law 61 colored icons.",
            ["PreviewPrimaryBtn"] = "Primary Action",
            ["PreviewEmeraldBtn"] = "Confirm",
            ["PreviewAmberBtn"] = "Attention",
            ["PreviewDangerBtn"] = "Disconnect",
            ["ScaleAuto"] = "Auto (100%)",
            ["ReducedMotionLabel"] = "Reduced Motion (disable hover/aurora animations)",
            ["SystemGeneralTitle"] = "GENERAL STORM ECOSYSTEM",
            ["SystemAppTitle"] = "STORM CONNECT SECURITY & ACCESS",
            ["CloseToTrayLabel"] = "Minimize to system tray when closing window [X]",
            ["StartMinimizedLabel"] = "Start minimized in system tray",
            ["SyncEcoProfileLabel"] = "Sync theme, accent, font, language & scale with STORM ecosystem",
            ["AutoUpdateIntervalLabel"] = "Auto-update check interval (hours)",
            ["OpenDataFolderBtn"] = "Open Data Folder",
            ["BackupOverviewTitle"] = "CONFIGURATION BACKUP & RESTORE",
            ["BackupOverviewDesc"] = "Export or import STORM CONNECT settings as clean JSON. Machine-bound passwords and host keys are excluded for safety.",
            ["BackupLayersTitle"] = "INCLUDED DATA LAYERS",
            ["BackupIncludeBook"] = "Address Book entries (without saved passwords)",
            ["BackupIncludeAudit"] = "Session Audit Log history",
            ["BackupExportBtn"] = "Export Backup JSON",
            ["BackupImportBtn"] = "Import Backup JSON",
            ["BackupSyncEcoNowBtn"] = "Sync Ecosystem Profile",
            ["BackupExportedOk"] = "Backup exported successfully.",
            ["BackupImportedOk"] = "Backup imported and applied.",
            ["BackupImportFailed"] = "Failed to import backup file.",
            ["EcoProfileSyncedOk"] = "Synchronized with STORM ecosystem profile.",
            ["GuideSearchPlaceholder"] = "Search instructions...",
            ["GuideNoMatches"] = "No guide sections match your query.",
            ["DeleteLabel"] = "Delete",
            ["SendLabel"] = "Send",
            ["FooterCenterReady"] = "E2EE Ready",
        };

        var l_es = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Escritorio remoto multimonitor rapido, archivos y conexion directa sin servidor",
            ["NavDashboard"] = "Conectar",
            ["NavViewer"] = "Sesión remota",
            ["NavFiles"] = "Archivos",
            ["NavAddressBook"] = "Libreta",
            ["NavNetwork"] = "Red y Relay",
            ["NavSettings"] = "Configuración y seguridad",
            ["MyStormId"] = "SU STORM ID",
            ["CopyId"] = "Copiar ID",
            ["CopyInvite"] = "Copiar código de invitación",
            ["Copied"] = "Copiado!",
            ["OneTimePin"] = "PIN UNICO",
            ["RefreshPin"] = "Renovar PIN",
            ["IncomingStatus"] = "Acceso entrante",
            ["EnableUnattendedLogin"] = "Habilitar acceso con contrasena fija",
            ["UnattendedSetBadge"] = "Contrasena permanente configurada",
            ["UnattendedNotSetBadge"] = "Sin contrasena",
            ["RelayOnline"] = "Malla sin servidor / Relay activo",
            ["RelayOffline"] = "Modo directo LAN / IPv6 listo",
            ["ActiveIncoming"] = "Invitados activos",
            ["QuickConnectTitle"] = "CONECTAR A DISPOSITIVO REMOTO",
            ["TargetPlaceholder"] = "STORM ID, IP:Puerto, [IPv6]:Puerto o codigo SC1-...",
            ["ConnectBtn"] = "Conectar",
            ["DisconnectBtn"] = "Desconectar",
            ["ConnMethodLabel"] = "Metodo de conexion",
            ["MethodAuto"] = "Auto (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Directo LAN / VPN / IP (Sin servidor)",
            ["MethodInvite"] = "Codigo de invitacion (SC1-... Sin servidor)",
            ["MethodRelay"] = "Relay en la nube / local (WSS)",
            ["StatusReady"] = "Listo. Ingrese un STORM ID de 9 digitos, IP:Puerto o codigo SC1-...",
            ["StatusConnectingDirect"] = "Conectando directamente (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Conectando por red local (LAN)...",
            ["StatusConnectingInvite"] = "Conectando por codigo de invitacion...",
            ["StatusConnectingRelay"] = "Conectando mediante el relay STORM CONNECT...",
            ["StatusWaitingConsent"] = "Esperando aprobacion del usuario remoto...",
            ["StatusDeclinedByHost"] = "Conexion rechazada por el usuario remoto.",
            ["StatusConnectedSimple"] = "Conectado",
            ["StatusIncomingDisabled"] = "Conexiones entrantes deshabilitadas en el equipo remoto.",
            ["StatusMissingChallenge"] = "Falta el desafio de autenticacion.",
            ["StatusInvalidChallenge"] = "Desafio de autenticacion no valido.",
            ["StatusClosedBeforeAuth"] = "Conexion cerrada antes de autorizar.",
            ["StatusInvalidAuthResp"] = "Respuesta de autorizacion no valida.",
            ["StatusWrongPinOrPwd"] = "PIN o contrasena incorrectos. Intente de nuevo o espere confirmacion.",
            ["StatusWaitingVideo"] = "Conectado. Cargando imagen de pantalla...",
            ["StatusRelayTimeout"] = "Tiempo de espera de emparejamiento agotado.",
            ["StatusSessionClosed"] = "Sesion cerrada",
            ["StatusConnectedTo"] = "Conectado a {0}",
            ["StatusConnected"] = "Conectado",
            ["StatusDisconnected"] = "Desconectado",
            ["StatusConnFailed"] = "Error de conexion",
            ["StatusPeerNoResponse"] = "El equipo remoto no responde (desconectado).",
            ["StatusConnectFirst"] = "Conectese primero para transferir archivos.",
            ["StatusWolSent"] = "Paquete Wake-on-LAN enviado a",
            ["StatusPwdSaved"] = "Contrasena permanente guardada (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Contrasena permanente borrada.",
            ["StatusSavedShot"] = "Captura guardada",
            ["ServerlessCardTitle"] = "ACCESO DIRECTO SIN SERVIDOR (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "Actualizar NAT / UPnP",
            ["NotAvailable"] = "No disponible",
            ["LanDevicesTitle"] = "DISPOSITIVOS EN LA RED LOCAL (LAN)",
            ["NoLanDevices"] = "Buscando dispositivos STORM CONNECT en la red local...",
            ["LiveTelemetry"] = "TELEMETRIA EN VIVO",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "Delta",
            ["LabelRtt"] = "Ping",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Monitor: sin sesion activa",
            ["MonitorDisplay"] = "Monitor {0} ({1}x{2})",
            ["SelectMonitor"] = "Pantalla",
            ["AllMonitors"] = "Todos los monitores ({0}x{1})",
            ["AllMonitorsShort"] = "Todos los monitores",
            ["BtnMoveWindow"] = "Mover ventana a pantalla",
            ["TipMoveWindow"] = "Mover la ventana activa al siguiente monitor",
            ["Qual90"] = "90% Máxima",
            ["Qual75"] = "75% Balance",
            ["Qual55"] = "55% Rapido",
            ["Qual35"] = "35% Bajo ancho de banda",
            ["AudioToggle"] = "Audio",
            ["StateOn"] = "Activado",
            ["StateOff"] = "Desactivado",
            ["Fullscreen"] = "Pantalla completa",
            ["CtrlAltDel"] = "Administrador de tareas",
            ["LockRemote"] = "Bloquear",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Captura",
            ["Chat"] = "Chat",
            ["ViewerIdle"] = "En espera",
            ["NoActiveSession"] = "Sin sesion remota activa. Conectese desde Inicio o Libreta.",
            ["DropFilesHint"] = "Arrastre archivos aqui para subirlos al instante",
            ["LocalFiles"] = "EQUIPO LOCAL",
            ["RemoteFiles"] = "EQUIPO REMOTO",
            ["UpFolder"] = "Subir",
            ["Refresh"] = "Actualizar",
            ["Upload"] = "Subir",
            ["Download"] = "Descargar",
            ["NewFolder"] = "Nueva carpeta",
            ["Delete"] = "Eliminar",
            ["FileReady"] = "Listo para transferir archivos (Arrastrar y soltar)",
            ["FileUploading"] = "Subiendo",
            ["FileDownloading"] = "Descargando",
            ["FileError"] = "Fallo",
            ["ColName"] = "NOMBRE",
            ["ColSize"] = "TAMAÑO",
            ["ColModified"] = "MODIFICADO",
            ["ColType"] = "TIPO",
            ["ColAlias"] = "DISPOSITIVO",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Equipo / Dirección IP",
            ["ColGroup"] = "GRUPO",
            ["ColMac"] = "Dirección MAC (WOL)",
            ["ColAuth"] = "ACCESO",
            ["ColActions"] = "ACCIONES",
            ["AuthSavedPwd"] = "Contrasena guardada",
            ["AuthPinOnly"] = "PIN / Aviso",
            ["DefaultGroup"] = "Estaciones",
            ["DefaultDeviceName"] = "PC remoto",
            ["AddDevice"] = "Agregar dispositivo",
            ["WakeOnLan"] = "Encender",
            ["DeleteBtn"] = "Eliminar",
            ["HintAlias"] = "Nombre del dispositivo",
            ["HintStormId"] = "STORM ID (9 digitos)",
            ["HintHost"] = "Host / IP / Codigo SC1",
            ["HintMac"] = "Direccion MAC (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Grupo",
            ["AddDevicePwdLabel"] = "Contrasena permanente (opcional, acceso sin PIN)",
            ["RelayServerUrl"] = "URL del Relay STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Puerto LAN / TCP directo",
            ["EnableRelay"] = "Usar relay en la nube como respaldo",
            ["SaveNetworkBtn"] = "Guardar red",
            ["EmbeddedRelay"] = "Iniciar servidor Relay integrado en este PC",
            ["StartHub"] = "Iniciar nodo",
            ["StopHub"] = "Detener nodo",
            ["HubStopped"] = "Detenido",
            ["HubListening"] = "Escuchando en",
            ["DeployNote"] = "Use la carpeta deploy/ (Docker / systemd / Nginx) para su servidor privado.",
            ["UnattendedPwd"] = "Contraseña de acceso desatendido",
            ["SavePassword"] = "Guardar contrasena",
            ["ClearPassword"] = "Borrar",
            ["PermControl"] = "Permitir mouse y teclado",
            ["PermClipboard"] = "Sincronizar portapapeles",
            ["PermFiles"] = "Permitir transferencia de archivos",
            ["PermAudio"] = "Permitir transmision de audio",
            ["PermSystem"] = "Permitir comandos del sistema",
            ["UiScale"] = "Escala de interfaz",
            ["AuditLogTitle"] = "REGISTRO DE SEGURIDAD Y CONEXIONES",
            ["ColTime"] = "FECHA Y HORA",
            ["ColPeer"] = "EQUIPO",
            ["ColMode"] = "CANAL",
            ["ColEvent"] = "EVENTO",
            ["AuditOutgoingConnected"] = "Conexion saliente establecida",
            ["AuditIncomingConnected"] = "Conexion entrante aceptada",
            ["ModeLanDirect"] = "LAN Directo",
            ["ModeDirectIp"] = "IP Directa",
            ["ModeWssRelay"] = "Relay WSS",
            ["ModeP2pUdp"] = "P2P Directo",
            ["CheckUpdates"] = "Actualizaciones",
            ["About"] = "Acerca de",
            ["TipLang"] = "Idioma de la interfaz",
            ["TipTheme"] = "Cambiar tema dinamicamente",
            ["TipAccent"] = "Cambiar color de acento",
            ["TipFont"] = "Cambiar fuente dinamicamente",
            ["TipUpdates"] = "Buscar actualizaciones",
            ["TipAbout"] = "Acerca de STORM CONNECT",
            ["ConsentTitle"] = "SOLICITUD DE CONEXION ENTRANTE",
            ["ConsentPermControl"] = "Permitir mouse y teclado",
            ["ConsentPermClipboard"] = "Permitir portapapeles",
            ["ConsentPermFiles"] = "Permitir archivos",
            ["ConsentPermAudio"] = "Permitir audio",
            ["AcceptFull"] = "Aceptar control total",
            ["AcceptView"] = "Solo ver",
            ["Decline"] = "Rechazar",
            ["AuthPromptTitle"] = "AUTENTICACION REMOTA",
            ["AuthPromptMsg"] = "Ingrese el PIN o la contrasena permanente (vacio para pedir permiso):",
            ["RememberConnectionChk"] = "Guardar conexion y contrasena (entrar sin PIN)",
            ["RememberAliasHint"] = "Nombre de conexion (Libreta)",
            ["Ok"] = "Aceptar",
            ["Cancel"] = "Cancelar",
            ["Close"] = "Cerrar",
            ["UpdateAvailableTitle"] = "ACTUALIZACION DISPONIBLE",
            ["UpdateBtn"] = "Actualizar",
            ["LaterBtn"] = "Mas tarde",
            ["UpToDateMsg"] = "Tiene la ultima version instalada",
            ["UpdateNewAvailable"] = "Nueva version disponible.",
            ["AboutDesc"] = "Escritorio remoto rapido, multimonitor DXGI, gestor de archivos, audio, portapapeles, Wake-on-LAN y conexion directa sin servidor.",
            ["TrayRestore"] = "Abrir STORM CONNECT",
            ["TrayAbout"] = "Acerca de",
            ["TrayExit"] = "Salir",
            ["AutoOsLang"] = "Sistema (Auto)",
            ["NavGuide"] = "Guía",
            ["TipToggleSidebar"] = "Contraer barra lateral",
            ["SasFingerprintLabel"] = "Código de seguridad (SAS)",
            ["SubTabAppearance"] = "Apariencia",
            ["SubTabSecurity"] = "Seguridad",
            ["SubTabAbout"] = "Acerca de",
            ["AboutKpiVersion"] = "Versión",
            ["AboutKpiPlatform"] = "Plataforma",
            ["AboutKpiProtocol"] = "Protocolo",
            ["AboutKpiMode"] = "Modo",
            ["AboutKpiEngine"] = "Motor",
            ["AboutKpiAccess"] = "Acceso",
            ["AboutModeInstalled"] = "Instalada",
            ["AboutModePortable"] = "Portátil",
            ["AboutAccessAdmin"] = "Administrador",
            ["AboutAccessUser"] = "Usuario",
            ["AboutAckTitle"] = "Agradecimientos y ecosistema",
            ["AboutAckBody"] = "Creado con .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay y el sistema de diseño STORM HYPER VELVET.",
            ["GuideTitle"] = "GUÍA RÁPIDA",
            ["GuideQuickTitle"] = "1. Conexión rápida",
            ["GuideQuickBody"] = "Introduce un STORM ID de 9 dígitos, IP:Port, [IPv6]:Port o código SC1-... Los equipos en LAN aparecen automáticamente.",
            ["GuideAuthTitle"] = "2. Seguridad y código SAS",
            ["GuideAuthBody"] = "Cada sesión usa ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Compara el código SAS en ambas pantallas.",
            ["GuideFilesTitle"] = "3. Gestor de archivos y arrastrar",
            ["GuideFilesBody"] = "Usa el gestor de doble panel o arrastra archivos sobre la pantalla remota con verificación SHA-256.",
            ["GuideRelayTitle"] = "4. Hub integrado y Relay propio",
            ["GuideRelayBody"] = "Inicia un hub local con un clic o despliega deploy/ con Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. Cliente Android",
            ["GuideAndroidBody"] = "Control táctil, zoom, cambio de monitor, descargas y actualización integrada.",
            ["FooterReady"] = "Listo",
            ["AppearanceNote"] = "Usa los selectores superiores para cambiar idioma (16 + Auto), tema (9), acento (13) y fuente (11) al instante.",
            ["SubTabSystem"] = "Sistema",
            ["SubTabBackup"] = "Copia de seguridad",
            ["AppearancePreviewTitle"] = "VISTA PREVIA EN VIVO",
            ["AppearancePreviewHint"] = "Bordes biselados de 1px, etiquetas en negrita, botones armonizados e iconos multicolores.",
            ["PreviewPrimaryBtn"] = "Acción principal",
            ["PreviewEmeraldBtn"] = "Confirmar",
            ["PreviewAmberBtn"] = "Atención",
            ["PreviewDangerBtn"] = "Desconectar",
            ["ScaleAuto"] = "Automático (100%)",
            ["ReducedMotionLabel"] = "Movimiento reducido (desactivar animaciones)",
            ["SystemGeneralTitle"] = "GENERAL STORM",
            ["SystemAppTitle"] = "SEGURIDAD Y ACCESO DE STORM CONNECT",
            ["CloseToTrayLabel"] = "Minimizar a la bandeja del sistema al cerrar [X]",
            ["StartMinimizedLabel"] = "Iniciar minimizado en la bandeja",
            ["SyncEcoProfileLabel"] = "Sincronizar tema, acento, fuente, idioma y escala con STORM",
            ["AutoUpdateIntervalLabel"] = "Intervalo de búsqueda de actualizaciones (horas)",
            ["OpenDataFolderBtn"] = "Abrir carpeta de datos",
            ["BackupOverviewTitle"] = "COPIA DE SEGURIDAD Y RESTAURACIÓN",
            ["BackupOverviewDesc"] = "Exporta o importa la configuración de STORM CONNECT en JSON. Las contraseñas locales se excluyen por seguridad.",
            ["BackupLayersTitle"] = "CAPAS DE DATOS INCLUIDAS",
            ["BackupIncludeBook"] = "Libreta de direcciones (sin contraseñas guardadas)",
            ["BackupIncludeAudit"] = "Historial del registro de auditoría",
            ["BackupExportBtn"] = "Exportar copia JSON",
            ["BackupImportBtn"] = "Importar copia JSON",
            ["BackupSyncEcoNowBtn"] = "Sincronizar perfil STORM",
            ["BackupExportedOk"] = "Copia de seguridad exportada correctamente.",
            ["BackupImportedOk"] = "Copia de seguridad importada y aplicada.",
            ["BackupImportFailed"] = "Error al importar el archivo de copia.",
            ["EcoProfileSyncedOk"] = "Sincronizado con el perfil del ecosistema STORM.",
            ["GuideSearchPlaceholder"] = "Buscar en la guía...",
            ["GuideNoMatches"] = "No se encontraron secciones coincidentes.",
            ["DeleteLabel"] = "Eliminar",
            ["SendLabel"] = "Enviar",
            ["FooterCenterReady"] = "Cifrado E2EE listo",
        };

        var l_fr = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Bureau a distance multi-ecrans rapide, fichiers et connexion directe sans serveur",
            ["NavDashboard"] = "Connexion",
            ["NavViewer"] = "Session distante",
            ["NavFiles"] = "Fichiers",
            ["NavAddressBook"] = "Carnet d'adresses",
            ["NavNetwork"] = "Réseau et relais",
            ["NavSettings"] = "Paramètres et sécurité",
            ["MyStormId"] = "VOTRE STORM ID",
            ["CopyId"] = "Copier ID",
            ["CopyInvite"] = "Copier code d'acces",
            ["Copied"] = "Copie!",
            ["OneTimePin"] = "PIN UNIQUE",
            ["RefreshPin"] = "Nouveau PIN",
            ["IncomingStatus"] = "Acces entrant",
            ["EnableUnattendedLogin"] = "Activer la connexion par mot de passe",
            ["UnattendedSetBadge"] = "Mot de passe permanent defini",
            ["UnattendedNotSetBadge"] = "Mot de passe non defini",
            ["RelayOnline"] = "Mesh sans serveur / Relais actif",
            ["RelayOffline"] = "Mode direct LAN / IPv6 pret",
            ["ActiveIncoming"] = "Invites actifs",
            ["QuickConnectTitle"] = "CONNEXION A UN APPAREIL DISTANT",
            ["TargetPlaceholder"] = "STORM ID, IP:Port, [IPv6]:Port ou code SC1-...",
            ["ConnectBtn"] = "Connecter",
            ["DisconnectBtn"] = "Déconnecter",
            ["ConnMethodLabel"] = "Methode de connexion",
            ["MethodAuto"] = "Auto (LAN / IPv6 / UPnP / Relais)",
            ["MethodDirect"] = "Direct LAN / VPN / IP (Sans serveur)",
            ["MethodInvite"] = "Code d'invitation (SC1-... Sans serveur)",
            ["MethodRelay"] = "Relais Cloud / Local (WSS)",
            ["StatusReady"] = "Pret. Entrez un STORM ID a 9 chiffres, IP:Port, IPv6 ou code SC1-...",
            ["StatusConnectingDirect"] = "Connexion directe (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Connexion via LAN Direct...",
            ["StatusConnectingInvite"] = "Connexion par code d'invitation...",
            ["StatusConnectingRelay"] = "Connexion via le relais STORM CONNECT...",
            ["StatusWaitingConsent"] = "En attente d'approbation distante...",
            ["StatusDeclinedByHost"] = "Connexion refusee par l'utilisateur distant.",
            ["StatusConnectedSimple"] = "Connecté",
            ["StatusIncomingDisabled"] = "Acces entrant desactive sur l'hote distant.",
            ["StatusMissingChallenge"] = "Defi d'authentification manquant.",
            ["StatusInvalidChallenge"] = "Defi d'authentification invalide.",
            ["StatusClosedBeforeAuth"] = "Connexion fermee avant authentification.",
            ["StatusInvalidAuthResp"] = "Reponse d'authentification invalide.",
            ["StatusWrongPinOrPwd"] = "PIN ou mot de passe incorrect. Reessayez ou attendez l'accord de l'hote.",
            ["StatusWaitingVideo"] = "Connecte. Chargement de l'ecran distant...",
            ["StatusRelayTimeout"] = "Delai d'appairage relais depasse.",
            ["StatusSessionClosed"] = "Session fermee",
            ["StatusConnectedTo"] = "Connecte a {0}",
            ["StatusConnected"] = "Connecte",
            ["StatusDisconnected"] = "Deconnecte",
            ["StatusConnFailed"] = "Echec de connexion",
            ["StatusPeerNoResponse"] = "L'appareil distant ne repond pas (hors ligne).",
            ["StatusConnectFirst"] = "Connectez-vous d'abord pour transferer des fichiers.",
            ["StatusWolSent"] = "Paquet Wake-on-LAN envoye a",
            ["StatusPwdSaved"] = "Mot de passe permanent enregistre (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Mot de passe permanent efface.",
            ["StatusSavedShot"] = "Capture enregistree",
            ["ServerlessCardTitle"] = "ACCES DIRECT SANS SERVEUR (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "Actualiser NAT / UPnP",
            ["NotAvailable"] = "Indisponible",
            ["LanDevicesTitle"] = "APPAREILS DETECTES SUR LE RESEAU LOCAL (LAN)",
            ["NoLanDevices"] = "Recherche d'appareils STORM CONNECT sur le LAN...",
            ["LiveTelemetry"] = "TELEMETRIE EN DIRECT",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbit/s",
            ["LabelDelta"] = "Delta",
            ["LabelRtt"] = "Ping",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Ecran : aucune session active",
            ["MonitorDisplay"] = "Ecran {0} ({1}x{2})",
            ["SelectMonitor"] = "Écran",
            ["AllMonitors"] = "Tous les ecrans ({0}x{1})",
            ["AllMonitorsShort"] = "Tous les ecrans",
            ["BtnMoveWindow"] = "Déplacer la fenêtre",
            ["TipMoveWindow"] = "Deplacer la fenetre active vers l'ecran suivant",
            ["Qual90"] = "90% Ultra",
            ["Qual75"] = "75% Equilibre",
            ["Qual55"] = "55% Rapide",
            ["Qual35"] = "35% Bas débit",
            ["AudioToggle"] = "Audio",
            ["StateOn"] = "Activé",
            ["StateOff"] = "Désactivé",
            ["Fullscreen"] = "Plein ecran",
            ["CtrlAltDel"] = "Gestionnaire des tâches",
            ["LockRemote"] = "Verrouiller",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Capture",
            ["Chat"] = "Discussion",
            ["ViewerIdle"] = "Inactif",
            ["NoActiveSession"] = "Aucune session distante active. Connectez-vous depuis l'accueil.",
            ["DropFilesHint"] = "Glissez-deposez des fichiers ici pour les envoyer",
            ["LocalFiles"] = "ORDINATEUR LOCAL",
            ["RemoteFiles"] = "ORDINATEUR DISTANT",
            ["UpFolder"] = "Parent",
            ["Refresh"] = "Actualiser",
            ["Upload"] = "Envoyer",
            ["Download"] = "Télécharger",
            ["NewFolder"] = "Nouveau dossier",
            ["Delete"] = "Supprimer",
            ["FileReady"] = "Pret pour le transfert de fichiers (Glisser-deposer actif)",
            ["FileUploading"] = "Envoi",
            ["FileDownloading"] = "Telechargement",
            ["FileError"] = "Erreur",
            ["ColName"] = "NOM",
            ["ColSize"] = "TAILLE",
            ["ColModified"] = "MODIFIE",
            ["ColType"] = "TYPE",
            ["ColAlias"] = "NOM D'APPAREIL",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Hôte / Adresse IP",
            ["ColGroup"] = "GROUPE",
            ["ColMac"] = "Adresse MAC (WOL)",
            ["ColAuth"] = "ACCES",
            ["ColActions"] = "ACTIONS",
            ["AuthSavedPwd"] = "Mot de passe sauve",
            ["AuthPinOnly"] = "PIN / Accord",
            ["DefaultGroup"] = "Postes de travail",
            ["DefaultDeviceName"] = "PC distant",
            ["AddDevice"] = "Ajouter",
            ["WakeOnLan"] = "Reveiller",
            ["DeleteBtn"] = "Supprimer",
            ["HintAlias"] = "Nom de l'appareil",
            ["HintStormId"] = "STORM ID (9 chiffres)",
            ["HintHost"] = "Hote / IP / Code SC1",
            ["HintMac"] = "Adresse MAC (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Groupe",
            ["AddDevicePwdLabel"] = "Mot de passe permanent (optionnel, connexion sans PIN)",
            ["RelayServerUrl"] = "URL du relais STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Port LAN / TCP direct",
            ["EnableRelay"] = "Activer le relais Cloud de secours",
            ["SaveNetworkBtn"] = "Enregistrer le reseau",
            ["EmbeddedRelay"] = "Demarrer un relais d'equipe integre sur ce PC",
            ["StartHub"] = "Demarrer le noeud",
            ["StopHub"] = "Arreter le noeud",
            ["HubStopped"] = "Arrete",
            ["HubListening"] = "Actif sur",
            ["DeployNote"] = "Utilisez le dossier deploy/ (Docker / systemd / Nginx) pour votre serveur.",
            ["UnattendedPwd"] = "Mot de passe d'acces permanent",
            ["SavePassword"] = "Enregistrer",
            ["ClearPassword"] = "Effacer",
            ["PermControl"] = "Autoriser souris et clavier",
            ["PermClipboard"] = "Synchroniser le presse-papiers",
            ["PermFiles"] = "Autoriser le transfert de fichiers",
            ["PermAudio"] = "Autoriser le streaming audio",
            ["PermSystem"] = "Autoriser les actions systeme (Verrouiller / Taches)",
            ["UiScale"] = "Echelle de l'interface",
            ["AuditLogTitle"] = "JOURNAL DE SECURITE ET CONNEXIONS",
            ["ColTime"] = "DATE & HEURE",
            ["ColPeer"] = "APPAREIL",
            ["ColMode"] = "CANAL",
            ["ColEvent"] = "EVENEMENT",
            ["AuditOutgoingConnected"] = "Connexion sortante etablie",
            ["AuditIncomingConnected"] = "Connexion entrante acceptee",
            ["ModeLanDirect"] = "LAN Direct",
            ["ModeDirectIp"] = "IP Directe",
            ["ModeWssRelay"] = "Relais WSS",
            ["ModeP2pUdp"] = "P2P Direct",
            ["CheckUpdates"] = "Mises a jour",
            ["About"] = "A propos",
            ["TipLang"] = "Langue de l'interface",
            ["TipTheme"] = "Changer le theme dynamiquement",
            ["TipAccent"] = "Changer la couleur d'accentuation",
            ["TipFont"] = "Changer la police dynamiquement",
            ["TipUpdates"] = "Verifier les mises a jour",
            ["TipAbout"] = "A propos de STORM CONNECT",
            ["ConsentTitle"] = "DEMANDE DE CONNEXION ENTRANTE",
            ["ConsentPermControl"] = "Autoriser souris et clavier",
            ["ConsentPermClipboard"] = "Autoriser le presse-papiers",
            ["ConsentPermFiles"] = "Autoriser les fichiers",
            ["ConsentPermAudio"] = "Autoriser l'audio",
            ["AcceptFull"] = "Accepter controle total",
            ["AcceptView"] = "Lecture seule",
            ["Decline"] = "Refuser",
            ["AuthPromptTitle"] = "AUTHENTIFICATION DISTANTE",
            ["AuthPromptMsg"] = "Entrez le PIN ou le mot de passe permanent (vide pour demander l'accord):",
            ["RememberConnectionChk"] = "Enregistrer la connexion et le mot de passe (sans PIN)",
            ["RememberAliasHint"] = "Nom de connexion (Carnet)",
            ["Ok"] = "OK",
            ["Cancel"] = "Annuler",
            ["Close"] = "Fermer",
            ["UpdateAvailableTitle"] = "MISE A JOUR DISPONIBLE",
            ["UpdateBtn"] = "Mettre a jour",
            ["LaterBtn"] = "Plus tard",
            ["UpToDateMsg"] = "Vous utilisez deja la derniere version",
            ["UpdateNewAvailable"] = "Nouvelle version disponible.",
            ["AboutDesc"] = "Bureau a distance haute vitesse, capture multi-ecrans DXGI, gestionnaire de fichiers, audio, presse-papiers, Wake-on-LAN et connexion directe sans serveur.",
            ["TrayRestore"] = "Ouvrir STORM CONNECT",
            ["TrayAbout"] = "A propos",
            ["TrayExit"] = "Quitter",
            ["AutoOsLang"] = "Système (Auto)",
            ["NavGuide"] = "Guide",
            ["TipToggleSidebar"] = "Afficher/masquer le panneau",
            ["SasFingerprintLabel"] = "Code de sécurité (SAS)",
            ["SubTabAppearance"] = "Apparence",
            ["SubTabSecurity"] = "Sécurité",
            ["SubTabAbout"] = "À propos",
            ["AboutKpiVersion"] = "Version",
            ["AboutKpiPlatform"] = "Plateforme",
            ["AboutKpiProtocol"] = "Protocole",
            ["AboutKpiMode"] = "Mode",
            ["AboutKpiEngine"] = "Moteur",
            ["AboutKpiAccess"] = "Accès",
            ["AboutModeInstalled"] = "Installée",
            ["AboutModePortable"] = "Portable",
            ["AboutAccessAdmin"] = "Administrateur",
            ["AboutAccessUser"] = "Utilisateur",
            ["AboutAckTitle"] = "Remerciements et écosystème",
            ["AboutAckBody"] = "Conçu avec .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay et le système STORM HYPER VELVET.",
            ["GuideTitle"] = "GUIDE RAPIDE",
            ["GuideQuickTitle"] = "1. Connexion rapide",
            ["GuideQuickBody"] = "Saisissez un STORM ID à 9 chiffres, IP:Port, [IPv6]:Port ou code SC1-... Les appareils LAN s'affichent automatiquement.",
            ["GuideAuthTitle"] = "2. Sécurité et code SAS",
            ["GuideAuthBody"] = "Toutes les sessions utilisent ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Comparez le code SAS sur les deux écrans.",
            ["GuideFilesTitle"] = "3. Gestionnaire de fichiers",
            ["GuideFilesBody"] = "Utilisez le double panneau ou glissez vos fichiers sur l'écran distant (SHA-256).",
            ["GuideRelayTitle"] = "4. Hub intégré et Relay privé",
            ["GuideRelayBody"] = "Démarrez un hub local en un clic ou déployez deploy/ via Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. Client Android",
            ["GuideAndroidBody"] = "Contrôle mobile avec zoom, changement d'écran, téléchargements et mise à jour intégrée.",
            ["FooterReady"] = "Prêt",
            ["AppearanceNote"] = "Utilisez les sélecteurs en haut pour changer langue (16 + Auto), thème (9), accent (13) et police (11).",
            ["SubTabSystem"] = "Système",
            ["SubTabBackup"] = "Sauvegarde",
            ["AppearancePreviewTitle"] = "APERÇU EN DIRECT",
            ["AppearancePreviewHint"] = "Biseaux fins de 1px, libellés en gras, boutons harmonisés et icônes multicolores.",
            ["PreviewPrimaryBtn"] = "Action principale",
            ["PreviewEmeraldBtn"] = "Confirmer",
            ["PreviewAmberBtn"] = "Attention",
            ["PreviewDangerBtn"] = "Déconnecter",
            ["ScaleAuto"] = "Automatique (100%)",
            ["ReducedMotionLabel"] = "Mouvement réduit (désactiver les animations)",
            ["SystemGeneralTitle"] = "GÉNÉRAL STORM",
            ["SystemAppTitle"] = "SÉCURITÉ ET ACCÈS STORM CONNECT",
            ["CloseToTrayLabel"] = "Réduire dans la zone de notification à la fermeture [X]",
            ["StartMinimizedLabel"] = "Démarrer réduit dans la barre système",
            ["SyncEcoProfileLabel"] = "Synchroniser thème, accent, police, langue et échelle avec STORM",
            ["AutoUpdateIntervalLabel"] = "Intervalle de vérification des mises à jour (heures)",
            ["OpenDataFolderBtn"] = "Ouvrir le dossier de données",
            ["BackupOverviewTitle"] = "SAUVEGARDE ET RESTAURATION",
            ["BackupOverviewDesc"] = "Exportez ou importez les paramètres STORM CONNECT en JSON. Les mots de passe liés au PC sont exclus.",
            ["BackupLayersTitle"] = "DONNÉES INCLUSES",
            ["BackupIncludeBook"] = "Carnet d'adresses (sans mots de passe enregistrés)",
            ["BackupIncludeAudit"] = "Journal d'audit des sessions",
            ["BackupExportBtn"] = "Exporter en JSON",
            ["BackupImportBtn"] = "Importer en JSON",
            ["BackupSyncEcoNowBtn"] = "Synchroniser le profil STORM",
            ["BackupExportedOk"] = "Sauvegarde exportée avec succès.",
            ["BackupImportedOk"] = "Sauvegarde importée et appliquée.",
            ["BackupImportFailed"] = "Échec de l'importation de la sauvegarde.",
            ["EcoProfileSyncedOk"] = "Synchronisé avec le profil de l'écosystème STORM.",
            ["GuideSearchPlaceholder"] = "Rechercher dans le guide...",
            ["GuideNoMatches"] = "Aucune section ne correspond à votre recherche.",
            ["DeleteLabel"] = "Supprimer",
            ["SendLabel"] = "Envoyer",
            ["FooterCenterReady"] = "Canal E2EE prêt",
        };

        var l_it = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Desktop remoto multi-monitor veloce, file e connessione diretta senza server",
            ["NavDashboard"] = "Connetti",
            ["NavViewer"] = "Sessione remota",
            ["NavFiles"] = "File",
            ["NavAddressBook"] = "Rubrica",
            ["NavNetwork"] = "Rete e Relay",
            ["NavSettings"] = "Impostazioni",
            ["MyStormId"] = "IL TUO STORM ID",
            ["CopyId"] = "Copia ID",
            ["CopyInvite"] = "Copia invito",
            ["Copied"] = "Copiato!",
            ["OneTimePin"] = "PIN MONOUSO",
            ["RefreshPin"] = "Aggiorna PIN",
            ["IncomingStatus"] = "Accesso in ingresso",
            ["EnableUnattendedLogin"] = "Abilita accesso con password fissa",
            ["UnattendedSetBadge"] = "Password fissa configurata",
            ["UnattendedNotSetBadge"] = "Password non impostata",
            ["RelayOnline"] = "Mesh senza server / Relay attivo",
            ["RelayOffline"] = "Modalita diretta LAN / IPv6 pronta",
            ["ActiveIncoming"] = "Ospiti attivi",
            ["QuickConnectTitle"] = "CONNETTI A DISPOSITIVO REMOTO",
            ["TargetPlaceholder"] = "STORM ID, IP:Porta, [IPv6]:Porta o codice SC1-...",
            ["ConnectBtn"] = "Connetti",
            ["DisconnectBtn"] = "Disconnetti",
            ["ConnMethodLabel"] = "Metodo di connessione",
            ["MethodAuto"] = "Auto (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Diretto LAN / VPN / IP (Senza server)",
            ["MethodInvite"] = "Codice invito (SC1-... Senza server)",
            ["MethodRelay"] = "Relay Cloud / Locale (WSS)",
            ["StatusReady"] = "Pronto. Inserisci STORM ID a 9 cifre, IP:Porta o codice SC1-...",
            ["StatusConnectingDirect"] = "Connessione diretta (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Connessione tramite LAN Direct...",
            ["StatusConnectingInvite"] = "Connessione tramite codice invito...",
            ["StatusConnectingRelay"] = "Connessione tramite relay STORM CONNECT...",
            ["StatusWaitingConsent"] = "In attesa di approvazione remota...",
            ["StatusDeclinedByHost"] = "Connessione rifiutata dall'utente remoto.",
            ["StatusConnectedSimple"] = "Connesso",
            ["StatusIncomingDisabled"] = "Connessioni in ingresso disabilitate sull'host.",
            ["StatusMissingChallenge"] = "Sfida di autenticazione mancante.",
            ["StatusInvalidChallenge"] = "Sfida di autenticazione non valida.",
            ["StatusClosedBeforeAuth"] = "Connessione chiusa prima dell'autorizzazione.",
            ["StatusInvalidAuthResp"] = "Risposta di autorizzazione non valida.",
            ["StatusWrongPinOrPwd"] = "PIN o password errati. Riprova o attendi conferma dall'host.",
            ["StatusWaitingVideo"] = "Connesso. Caricamento immagine schermo...",
            ["StatusRelayTimeout"] = "Timeout associazione relay.",
            ["StatusSessionClosed"] = "Sessione chiusa",
            ["StatusConnectedTo"] = "Connesso a {0}",
            ["StatusConnected"] = "Connesso",
            ["StatusDisconnected"] = "Disconnesso",
            ["StatusConnFailed"] = "Connessione fallita",
            ["StatusPeerNoResponse"] = "Dispositivo remoto non raggiungibile.",
            ["StatusConnectFirst"] = "Connettiti prima per inviare i file.",
            ["StatusWolSent"] = "Pacchetto Wake-on-LAN inviato a",
            ["StatusPwdSaved"] = "Password salvata (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Password rimossa.",
            ["StatusSavedShot"] = "Screenshot salvato",
            ["ServerlessCardTitle"] = "ACCESSO DIRETTO SENZA SERVER (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "Aggiorna NAT / UPnP",
            ["NotAvailable"] = "Non disponibile",
            ["LanDevicesTitle"] = "DISPOSITIVI NELLA RETE LOCALE (LAN)",
            ["NoLanDevices"] = "Ricerca dispositivi STORM CONNECT nella LAN...",
            ["LiveTelemetry"] = "TELEMETRIA IN TEMPO REALE",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "Delta",
            ["LabelRtt"] = "Ping",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Monitor: nessuna sessione",
            ["MonitorDisplay"] = "Monitor {0} ({1}x{2})",
            ["SelectMonitor"] = "Schermo",
            ["AllMonitors"] = "Tutti i monitor ({0}x{1})",
            ["AllMonitorsShort"] = "Tutti i monitor",
            ["BtnMoveWindow"] = "Sposta finestra su schermo",
            ["TipMoveWindow"] = "Sposta la finestra attiva sul monitor successivo",
            ["Qual90"] = "90% Massima",
            ["Qual75"] = "75% Bilanciato",
            ["Qual55"] = "55% Veloce",
            ["Qual35"] = "35% Bassa banda",
            ["AudioToggle"] = "Audio",
            ["StateOn"] = "Attivo",
            ["StateOff"] = "Disattivo",
            ["Fullscreen"] = "Schermo intero",
            ["CtrlAltDel"] = "Gestione attività",
            ["LockRemote"] = "Blocca",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Cattura",
            ["Chat"] = "Chat",
            ["ViewerIdle"] = "Inattivo",
            ["NoActiveSession"] = "Nessuna sessione attiva. Connettiti dalla dashboard o rubrica.",
            ["DropFilesHint"] = "Trascina qui i file per caricarli subito",
            ["LocalFiles"] = "COMPUTER LOCALE",
            ["RemoteFiles"] = "COMPUTER REMOTO",
            ["UpFolder"] = "Su",
            ["Refresh"] = "Aggiorna",
            ["Upload"] = "Carica",
            ["Download"] = "Scarica",
            ["NewFolder"] = "Nuova cartella",
            ["Delete"] = "Elimina",
            ["FileReady"] = "Pronto per il trasferimento file",
            ["FileUploading"] = "Invio",
            ["FileDownloading"] = "Download",
            ["FileError"] = "Errore",
            ["ColName"] = "NOME",
            ["ColSize"] = "DIMENSIONE",
            ["ColModified"] = "MODIFICATO",
            ["ColType"] = "TIPO",
            ["ColAlias"] = "DISPOSITIVO",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Host / Indirizzo IP",
            ["ColGroup"] = "GRUPPO",
            ["ColMac"] = "Indirizzo MAC (WOL)",
            ["ColAuth"] = "ACCESSO",
            ["ColActions"] = "AZIONI",
            ["AuthSavedPwd"] = "Password salvata",
            ["AuthPinOnly"] = "PIN / Consenso",
            ["DefaultGroup"] = "Postazioni",
            ["DefaultDeviceName"] = "PC remoto",
            ["AddDevice"] = "Aggiungi dispositivo",
            ["WakeOnLan"] = "Sveglia",
            ["DeleteBtn"] = "Elimina",
            ["HintAlias"] = "Nome dispositivo",
            ["HintStormId"] = "STORM ID (9 cifre)",
            ["HintHost"] = "Host / IP / Codice SC1",
            ["HintMac"] = "Indirizzo MAC (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Gruppo",
            ["AddDevicePwdLabel"] = "Password fissa (opzionale, accesso senza PIN)",
            ["RelayServerUrl"] = "URL Relay STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Porta LAN / TCP diretta",
            ["EnableRelay"] = "Abilita relay Cloud di riserva",
            ["SaveNetworkBtn"] = "Salva impostazioni rete",
            ["EmbeddedRelay"] = "Avvia hub Relay integrato su questo PC",
            ["StartHub"] = "Avvia hub",
            ["StopHub"] = "Ferma hub",
            ["HubStopped"] = "Fermo",
            ["HubListening"] = "Attivo su",
            ["DeployNote"] = "Usa deploy/ (Docker / systemd / Nginx) per il tuo server privato.",
            ["UnattendedPwd"] = "Password di accesso permanente",
            ["SavePassword"] = "Salva password",
            ["ClearPassword"] = "Cancella",
            ["PermControl"] = "Consenti controllo mouse e tastiera",
            ["PermClipboard"] = "Sincronizza appunti",
            ["PermFiles"] = "Consenti trasferimento file",
            ["PermAudio"] = "Consenti audio",
            ["PermSystem"] = "Consenti comandi di sistema",
            ["UiScale"] = "Scala interfaccia",
            ["AuditLogTitle"] = "REGISTRO DI SICUREZZA E CONNESSIONI",
            ["ColTime"] = "DATA E ORA",
            ["ColPeer"] = "DISPOSITIVO",
            ["ColMode"] = "CANALE",
            ["ColEvent"] = "EVENTO",
            ["AuditOutgoingConnected"] = "Connessione in uscita stabilita",
            ["AuditIncomingConnected"] = "Connessione in ingresso accettata",
            ["ModeLanDirect"] = "LAN Diretta",
            ["ModeDirectIp"] = "IP Diretto",
            ["ModeWssRelay"] = "Relay WSS",
            ["ModeP2pUdp"] = "P2P Diretto",
            ["CheckUpdates"] = "Aggiornamenti",
            ["About"] = "Info",
            ["TipLang"] = "Lingua interfaccia",
            ["TipTheme"] = "Cambia tema dinamicamente",
            ["TipAccent"] = "Cambia colore accento",
            ["TipFont"] = "Cambia carattere dinamicamente",
            ["TipUpdates"] = "Controlla aggiornamenti",
            ["TipAbout"] = "Informazioni su STORM CONNECT",
            ["ConsentTitle"] = "RICHIESTA DI CONNESSIONE IN INGRESSO",
            ["ConsentPermControl"] = "Consenti mouse e tastiera",
            ["ConsentPermClipboard"] = "Consenti appunti",
            ["ConsentPermFiles"] = "Consenti file",
            ["ConsentPermAudio"] = "Consenti audio",
            ["AcceptFull"] = "Accetta controllo completo",
            ["AcceptView"] = "Solo visualizzazione",
            ["Decline"] = "Rifiuta",
            ["AuthPromptTitle"] = "AUTENTICAZIONE REMOTA",
            ["AuthPromptMsg"] = "Inserisci PIN o password fissa (vuoto per richiesta manuale):",
            ["RememberConnectionChk"] = "Salva connessione e password (accesso senza PIN)",
            ["RememberAliasHint"] = "Nome connessione (Rubrica)",
            ["Ok"] = "OK",
            ["Cancel"] = "Annulla",
            ["Close"] = "Chiudi",
            ["UpdateAvailableTitle"] = "AGGIORNAMENTO DISPONIBILE",
            ["UpdateBtn"] = "Aggiorna",
            ["LaterBtn"] = "Più tardi",
            ["UpToDateMsg"] = "Versione già aggiornata",
            ["UpdateNewAvailable"] = "Nuova versione disponibile.",
            ["AboutDesc"] = "Desktop remoto veloce, streaming multi-monitor DXGI, gestione file, audio, appunti, Wake-on-LAN e connessione diretta senza server.",
            ["TrayRestore"] = "Apri STORM CONNECT",
            ["TrayAbout"] = "Info",
            ["TrayExit"] = "Esci",
            ["AutoOsLang"] = "Sistema (Auto)",
            ["NavGuide"] = "Guida",
            ["TipToggleSidebar"] = "Mostra/nascondi barra laterale",
            ["SasFingerprintLabel"] = "Codice di sicurezza (SAS)",
            ["SubTabAppearance"] = "Aspetto",
            ["SubTabSecurity"] = "Sicurezza",
            ["SubTabAbout"] = "Info",
            ["AboutKpiVersion"] = "Versione",
            ["AboutKpiPlatform"] = "Piattaforma",
            ["AboutKpiProtocol"] = "Protocollo",
            ["AboutKpiMode"] = "Modalità",
            ["AboutKpiEngine"] = "Motore",
            ["AboutKpiAccess"] = "Accesso",
            ["AboutModeInstalled"] = "Installata",
            ["AboutModePortable"] = "Portatile",
            ["AboutAccessAdmin"] = "Amministratore",
            ["AboutAccessUser"] = "Utente",
            ["AboutAckTitle"] = "Ringraziamenti ed ecosistema",
            ["AboutAckBody"] = "Realizzato con .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay e il design system STORM HYPER VELVET.",
            ["GuideTitle"] = "GUIDA RAPIDA",
            ["GuideQuickTitle"] = "1. Connessione rapida",
            ["GuideQuickBody"] = "Inserisci uno STORM ID a 9 cifre, IP:Port, [IPv6]:Port o codice SC1-... I dispositivi LAN appaiono automaticamente.",
            ["GuideAuthTitle"] = "2. Sicurezza e codice SAS",
            ["GuideAuthBody"] = "Ogni sessione usa ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Confronta il codice SAS su entrambi gli schermi.",
            ["GuideFilesTitle"] = "3. Gestore file e Drag-and-Drop",
            ["GuideFilesBody"] = "Usa il gestore a doppio pannello o trascina i file sullo schermo remoto (SHA-256).",
            ["GuideRelayTitle"] = "4. Hub integrato e Relay privato",
            ["GuideRelayBody"] = "Avvia un hub locale con un clic o distribuisci deploy/ con Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. Client Android",
            ["GuideAndroidBody"] = "Controllo mobile con zoom, cambio monitor, download e aggiornamento integrato.",
            ["FooterReady"] = "Pronto",
            ["AppearanceNote"] = "Usa i selettori in alto per cambiare lingua (16 + Auto), tema (9), accento (13) e carattere (11).",
            ["SubTabSystem"] = "Sistema",
            ["SubTabBackup"] = "Backup",
            ["AppearancePreviewTitle"] = "ANTEPRIMA ASPETTO DAL VIVO",
            ["AppearancePreviewHint"] = "Bordi smussati da 1px, etichette in grassetto, pulsanti armonizzati e icone multicolore.",
            ["PreviewPrimaryBtn"] = "Azione principale",
            ["PreviewEmeraldBtn"] = "Conferma",
            ["PreviewAmberBtn"] = "Attenzione",
            ["PreviewDangerBtn"] = "Disconnetti",
            ["ScaleAuto"] = "Automatico (100%)",
            ["ReducedMotionLabel"] = "Movimento ridotto (disattiva animazioni)",
            ["SystemGeneralTitle"] = "GENERALE STORM",
            ["SystemAppTitle"] = "SICUREZZA E ACCESSO STORM CONNECT",
            ["CloseToTrayLabel"] = "Riduci nella barra di sistema alla chiusura [X]",
            ["StartMinimizedLabel"] = "Avvia ridotto nella barra di sistema",
            ["SyncEcoProfileLabel"] = "Sincronizza tema, accento, carattere, lingua e scala con STORM",
            ["AutoUpdateIntervalLabel"] = "Intervallo controllo aggiornamenti (ore)",
            ["OpenDataFolderBtn"] = "Apri cartella dati",
            ["BackupOverviewTitle"] = "BACKUP E RIPRISTINO CONFIGURAZIONE",
            ["BackupOverviewDesc"] = "Esporta o importa le impostazioni di STORM CONNECT in JSON. Le password locali vengono escluse per sicurezza.",
            ["BackupLayersTitle"] = "DATI INCLUSI",
            ["BackupIncludeBook"] = "Rubrica dispositivi (senza password salvate)",
            ["BackupIncludeAudit"] = "Registro eventi sessioni",
            ["BackupExportBtn"] = "Esporta backup JSON",
            ["BackupImportBtn"] = "Importa backup JSON",
            ["BackupSyncEcoNowBtn"] = "Sincronizza profilo STORM",
            ["BackupExportedOk"] = "Backup esportato correttamente.",
            ["BackupImportedOk"] = "Backup importato e applicato.",
            ["BackupImportFailed"] = "Impossibile importare il file di backup.",
            ["EcoProfileSyncedOk"] = "Sincronizzato con il profilo ecosistema STORM.",
            ["GuideSearchPlaceholder"] = "Cerca nella guida...",
            ["GuideNoMatches"] = "Nessuna sezione trovata per la ricerca.",
            ["DeleteLabel"] = "Elimina",
            ["SendLabel"] = "Invia",
            ["FooterCenterReady"] = "Canale E2EE pronto",
        };

        var l_pt_BR = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Acesso remoto multimonitor rapido, arquivos e conexao direta sem servidor",
            ["NavDashboard"] = "Conectar",
            ["NavViewer"] = "Sessao remota",
            ["NavFiles"] = "Arquivos",
            ["NavAddressBook"] = "Contatos",
            ["NavNetwork"] = "Rede e Relay",
            ["NavSettings"] = "Configurações e segurança",
            ["MyStormId"] = "SEU STORM ID",
            ["CopyId"] = "Copiar ID",
            ["CopyInvite"] = "Copiar convite",
            ["Copied"] = "Copiado!",
            ["OneTimePin"] = "PIN UNICO",
            ["RefreshPin"] = "Atualizar PIN",
            ["IncomingStatus"] = "Acesso de entrada",
            ["EnableUnattendedLogin"] = "Ativar login com senha fixa",
            ["UnattendedSetBadge"] = "Senha permanente definida",
            ["UnattendedNotSetBadge"] = "Senha nao definida",
            ["RelayOnline"] = "Rede sem servidor / Relay ativo",
            ["RelayOffline"] = "Modo direto LAN / IPv6 pronto",
            ["ActiveIncoming"] = "Convidados ativos",
            ["QuickConnectTitle"] = "CONECTAR AO DISPOSITIVO REMOTO",
            ["TargetPlaceholder"] = "STORM ID, IP:Porta, [IPv6]:Porta ou codigo SC1-...",
            ["ConnectBtn"] = "Conectar",
            ["DisconnectBtn"] = "Desconectar",
            ["ConnMethodLabel"] = "Metodo de conexao",
            ["MethodAuto"] = "Auto (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Direto LAN / VPN / IP (Sem servidor)",
            ["MethodInvite"] = "Codigo de convite (SC1-... Sem servidor)",
            ["MethodRelay"] = "Relay Nuvem / Local (WSS)",
            ["StatusReady"] = "Pronto. Digite um STORM ID de 9 digitos, IP:Porta ou SC1-...",
            ["StatusConnectingDirect"] = "Conectando diretamente (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Conectando via LAN Direct...",
            ["StatusConnectingInvite"] = "Conectando por codigo de convite...",
            ["StatusConnectingRelay"] = "Conectando via relay STORM CONNECT...",
            ["StatusWaitingConsent"] = "Aguardando aprovacao remota...",
            ["StatusDeclinedByHost"] = "Conexao recusada pelo usuario remoto.",
            ["StatusConnectedSimple"] = "Conectado",
            ["StatusIncomingDisabled"] = "Conexoes de entrada desativadas no host.",
            ["StatusMissingChallenge"] = "Desafio de autenticacao ausente.",
            ["StatusInvalidChallenge"] = "Desafio de autenticacao invalido.",
            ["StatusClosedBeforeAuth"] = "Conexao encerrada antes da autorizacao.",
            ["StatusInvalidAuthResp"] = "Resposta de autorizacao invalida.",
            ["StatusWrongPinOrPwd"] = "PIN ou senha incorretos. Tente novamente ou aguarde aprovacao.",
            ["StatusWaitingVideo"] = "Conectado. Carregando imagem da tela...",
            ["StatusRelayTimeout"] = "Tempo limite do relay expirado.",
            ["StatusSessionClosed"] = "Sessao encerrada",
            ["StatusConnectedTo"] = "Conectado a {0}",
            ["StatusConnected"] = "Conectado",
            ["StatusDisconnected"] = "Desconectado",
            ["StatusConnFailed"] = "Falha na conexao",
            ["StatusPeerNoResponse"] = "O dispositivo remoto nao respondeu.",
            ["StatusConnectFirst"] = "Conecte-se primeiro para enviar arquivos.",
            ["StatusWolSent"] = "Pacote Wake-on-LAN enviado para",
            ["StatusPwdSaved"] = "Senha salva (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Senha removida.",
            ["StatusSavedShot"] = "Captura salva",
            ["ServerlessCardTitle"] = "ACESSO DIRETO SEM SERVIDOR (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "Atualizar NAT / UPnP",
            ["NotAvailable"] = "Indisponivel",
            ["LanDevicesTitle"] = "DISPOSITIVOS NA REDE LOCAL (LAN)",
            ["NoLanDevices"] = "Procurando dispositivos STORM CONNECT na rede local...",
            ["LiveTelemetry"] = "TELEMETRIA AO VIVO",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "Delta",
            ["LabelRtt"] = "Ping",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Monitor: sem sessao",
            ["MonitorDisplay"] = "Monitor {0} ({1}x{2})",
            ["SelectMonitor"] = "Tela",
            ["AllMonitors"] = "Todos os monitores ({0}x{1})",
            ["AllMonitorsShort"] = "Todos os monitores",
            ["BtnMoveWindow"] = "Mover janela para tela",
            ["TipMoveWindow"] = "Mover janela ativa para o proximo monitor",
            ["Qual90"] = "90% Máxima",
            ["Qual75"] = "75% Equilibrado",
            ["Qual55"] = "55% Rapido",
            ["Qual35"] = "35% Banda reduzida",
            ["AudioToggle"] = "Audio",
            ["StateOn"] = "Ativado",
            ["StateOff"] = "Desativado",
            ["Fullscreen"] = "Tela cheia",
            ["CtrlAltDel"] = "Gerenciador de tarefas",
            ["LockRemote"] = "Bloquear",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Captura",
            ["Chat"] = "Chat",
            ["ViewerIdle"] = "Aguardando",
            ["NoActiveSession"] = "Sem sessao ativa. Conecte pelo Painel ou Contatos.",
            ["DropFilesHint"] = "Arraste arquivos aqui para enviar imediatamente",
            ["LocalFiles"] = "COMPUTADOR LOCAL",
            ["RemoteFiles"] = "COMPUTADOR REMOTO",
            ["UpFolder"] = "Acima",
            ["Refresh"] = "Atualizar",
            ["Upload"] = "Enviar",
            ["Download"] = "Baixar",
            ["NewFolder"] = "Nova pasta",
            ["Delete"] = "Excluir",
            ["FileReady"] = "Pronto para transferencia de arquivos",
            ["FileUploading"] = "Enviando",
            ["FileDownloading"] = "Baixando",
            ["FileError"] = "Falha",
            ["ColName"] = "NOME",
            ["ColSize"] = "TAMANHO",
            ["ColModified"] = "MODIFICADO",
            ["ColType"] = "TIPO",
            ["ColAlias"] = "DISPOSITIVO",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Servidor / Endereço IP",
            ["ColGroup"] = "GRUPO",
            ["ColMac"] = "Endereço MAC (WOL)",
            ["ColAuth"] = "ACESSO",
            ["ColActions"] = "AÇÕES",
            ["AuthSavedPwd"] = "Senha salva",
            ["AuthPinOnly"] = "PIN / Aviso",
            ["DefaultGroup"] = "Estacoes",
            ["DefaultDeviceName"] = "PC remoto",
            ["AddDevice"] = "Adicionar dispositivo",
            ["WakeOnLan"] = "Acordar",
            ["DeleteBtn"] = "Excluir",
            ["HintAlias"] = "Nome do dispositivo",
            ["HintStormId"] = "STORM ID (9 digitos)",
            ["HintHost"] = "Host / IP / Codigo SC1",
            ["HintMac"] = "Endereco MAC (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Grupo",
            ["AddDevicePwdLabel"] = "Senha fixa (opcional, entrar sem PIN)",
            ["RelayServerUrl"] = "URL do Relay STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Porta LAN / TCP direta",
            ["EnableRelay"] = "Ativar fallback do Relay em nuvem",
            ["SaveNetworkBtn"] = "Salvar rede",
            ["EmbeddedRelay"] = "Executar hub Relay integrado neste PC",
            ["StartHub"] = "Iniciar hub",
            ["StopHub"] = "Parar hub",
            ["HubStopped"] = "Parado",
            ["HubListening"] = "Ativo em",
            ["DeployNote"] = "Use a pasta deploy/ (Docker / systemd / Nginx) para servidor proprio.",
            ["UnattendedPwd"] = "Senha de acesso permanente",
            ["SavePassword"] = "Salvar senha",
            ["ClearPassword"] = "Limpar",
            ["PermControl"] = "Permitir mouse e teclado",
            ["PermClipboard"] = "Permitir área de transferência bidirecional",
            ["PermFiles"] = "Permitir transferencia de arquivos",
            ["PermAudio"] = "Permitir streaming de audio",
            ["PermSystem"] = "Permitir acoes do sistema",
            ["UiScale"] = "Escala da interface",
            ["AuditLogTitle"] = "REGISTRO DE SEGURANCA E CONEXOES",
            ["ColTime"] = "DATA E HORA",
            ["ColPeer"] = "DISPOSITIVO",
            ["ColMode"] = "CANAL",
            ["ColEvent"] = "EVENTO",
            ["AuditOutgoingConnected"] = "Conexao de saida estabelecida",
            ["AuditIncomingConnected"] = "Conexao de entrada aceita",
            ["ModeLanDirect"] = "LAN Direta",
            ["ModeDirectIp"] = "IP Direto",
            ["ModeWssRelay"] = "Relay WSS",
            ["ModeP2pUdp"] = "P2P Direto",
            ["CheckUpdates"] = "Atualizacoes",
            ["About"] = "Sobre",
            ["TipLang"] = "Idioma da interface",
            ["TipTheme"] = "Trocar tema dinamicamente",
            ["TipAccent"] = "Trocar cor de destaque",
            ["TipFont"] = "Trocar fonte dinamicamente",
            ["TipUpdates"] = "Verificar atualizacoes",
            ["TipAbout"] = "Sobre STORM CONNECT",
            ["ConsentTitle"] = "SOLICITACAO DE CONEXAO",
            ["ConsentPermControl"] = "Permitir mouse e teclado",
            ["ConsentPermClipboard"] = "Permitir area de transferencia",
            ["ConsentPermFiles"] = "Permitir arquivos",
            ["ConsentPermAudio"] = "Permitir audio",
            ["AcceptFull"] = "Aceitar controle total",
            ["AcceptView"] = "Apenas visualizar",
            ["Decline"] = "Recusar",
            ["AuthPromptTitle"] = "AUTENTICACAO REMOTA",
            ["AuthPromptMsg"] = "Digite o PIN ou senha permanente (vazio para pedir permissao):",
            ["RememberConnectionChk"] = "Salvar conexao e senha (login sem PIN)",
            ["RememberAliasHint"] = "Nome da conexao (Contatos)",
            ["Ok"] = "OK",
            ["Cancel"] = "Cancelar",
            ["Close"] = "Fechar",
            ["UpdateAvailableTitle"] = "ATUALIZACAO DISPONIVEL",
            ["UpdateBtn"] = "Atualizar",
            ["LaterBtn"] = "Depois",
            ["UpToDateMsg"] = "Voce ja tem a versao mais recente",
            ["UpdateNewAvailable"] = "Nova versao disponivel.",
            ["AboutDesc"] = "Acesso remoto rapido, multimonitor DXGI, gerenciador de arquivos, audio, area de transferencia, Wake-on-LAN e conexao direta sem servidor.",
            ["TrayRestore"] = "Abrir STORM CONNECT",
            ["TrayAbout"] = "Sobre",
            ["TrayExit"] = "Sair",
            ["AutoOsLang"] = "Sistema (Auto)",
            ["NavGuide"] = "Guia",
            ["TipToggleSidebar"] = "Alternar barra lateral",
            ["SasFingerprintLabel"] = "Código de segurança (SAS)",
            ["SubTabAppearance"] = "Aparência",
            ["SubTabSecurity"] = "Segurança",
            ["SubTabAbout"] = "Sobre",
            ["AboutKpiVersion"] = "Versão",
            ["AboutKpiPlatform"] = "Plataforma",
            ["AboutKpiProtocol"] = "Protocolo",
            ["AboutKpiMode"] = "Modo",
            ["AboutKpiEngine"] = "Motor",
            ["AboutKpiAccess"] = "Acesso",
            ["AboutModeInstalled"] = "Instalada",
            ["AboutModePortable"] = "Portátil",
            ["AboutAccessAdmin"] = "Administrador",
            ["AboutAccessUser"] = "Usuário",
            ["AboutAckTitle"] = "Agradecimentos e ecossistema",
            ["AboutAckBody"] = "Desenvolvido com .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay e o sistema STORM HYPER VELVET.",
            ["GuideTitle"] = "GUIA RÁPIDO",
            ["GuideQuickTitle"] = "1. Conexão rápida",
            ["GuideQuickBody"] = "Digite um STORM ID de 9 dígitos, IP:Port, [IPv6]:Port ou código SC1-... Dispositivos na LAN aparecem automaticamente.",
            ["GuideAuthTitle"] = "2. Segurança e código SAS",
            ["GuideAuthBody"] = "Cada sessão usa ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Compare o código SAS nas duas telas.",
            ["GuideFilesTitle"] = "3. Gerenciador de arquivos",
            ["GuideFilesBody"] = "Use o painel duplo ou arraste arquivos direto para a tela remota (SHA-256).",
            ["GuideRelayTitle"] = "4. Hub integrado e Relay próprio",
            ["GuideRelayBody"] = "Inicie um hub local com um clique ou implante deploy/ com Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. Cliente Android",
            ["GuideAndroidBody"] = "Controle móvel com zoom, troca de monitor, downloads e atualização integrada.",
            ["FooterReady"] = "Pronto",
            ["AppearanceNote"] = "Use os seletores no topo para alternar idioma (16 + Auto), tema (9), destaque (13) e fonte (11).",
            ["SubTabSystem"] = "Sistema",
            ["SubTabBackup"] = "Backup",
            ["AppearancePreviewTitle"] = "PRÉ-VISUALIZAÇÃO AO VIVO",
            ["AppearancePreviewHint"] = "Bordas chanfradas de 1px, rótulos em negrito, botões harmonizados e ícones coloridos.",
            ["PreviewPrimaryBtn"] = "Ação principal",
            ["PreviewEmeraldBtn"] = "Confirmar",
            ["PreviewAmberBtn"] = "Atenção",
            ["PreviewDangerBtn"] = "Desconectar",
            ["ScaleAuto"] = "Automático (100%)",
            ["ReducedMotionLabel"] = "Movimento reduzido (desativar animações)",
            ["SystemGeneralTitle"] = "GERAL STORM",
            ["SystemAppTitle"] = "SEGURANÇA E ACESSO STORM CONNECT",
            ["CloseToTrayLabel"] = "Minimizar para a bandeja do sistema ao fechar [X]",
            ["StartMinimizedLabel"] = "Iniciar minimizado na bandeja",
            ["SyncEcoProfileLabel"] = "Sincronizar tema, destaque, fonte, idioma e escala com o STORM",
            ["AutoUpdateIntervalLabel"] = "Intervalo de verificação de atualizações (horas)",
            ["OpenDataFolderBtn"] = "Abrir pasta de dados",
            ["BackupOverviewTitle"] = "BACKUP E RESTAURAÇÃO",
            ["BackupOverviewDesc"] = "Exporte ou importe as configurações do STORM CONNECT em JSON. Senhas vinculadas ao dispositivo são excluídas.",
            ["BackupLayersTitle"] = "CAMADAS DE DADOS INCLUÍDAS",
            ["BackupIncludeBook"] = "Catálogo de endereços (sem senhas salvas)",
            ["BackupIncludeAudit"] = "Histórico de auditoria de sessões",
            ["BackupExportBtn"] = "Exportar backup JSON",
            ["BackupImportBtn"] = "Importar backup JSON",
            ["BackupSyncEcoNowBtn"] = "Sincronizar perfil STORM",
            ["BackupExportedOk"] = "Backup exportado com sucesso.",
            ["BackupImportedOk"] = "Backup importado e aplicado.",
            ["BackupImportFailed"] = "Falha ao importar arquivo de backup.",
            ["EcoProfileSyncedOk"] = "Sincronizado com o perfil do ecossistema STORM.",
            ["GuideSearchPlaceholder"] = "Pesquisar no guia...",
            ["GuideNoMatches"] = "Nenhuma seção encontrada para sua busca.",
            ["DeleteLabel"] = "Excluir",
            ["SendLabel"] = "Enviar",
            ["FooterCenterReady"] = "Canal E2EE pronto",
        };

        var l_vi = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Máy tính từ xa đa màn hình tốc độ cao, truyền tệp & chuyển tiếp không máy chủ",
            ["NavDashboard"] = "Kết nối",
            ["NavViewer"] = "Phiên từ xa",
            ["NavFiles"] = "Quản lý tệp",
            ["NavAddressBook"] = "Danh bạ",
            ["NavNetwork"] = "Mạng & Relay",
            ["NavSettings"] = "Cài đặt & Bảo mật",
            ["MyStormId"] = "STORM ID CỦA BẠN",
            ["CopyId"] = "Sao chép ID",
            ["CopyInvite"] = "Sao chép mã mời",
            ["Copied"] = "Đã sao chép!",
            ["OneTimePin"] = "MÃ PIN DÙNG MỘT LẦN",
            ["RefreshPin"] = "Làm mới PIN",
            ["IncomingStatus"] = "Truy cập đến",
            ["EnableUnattendedLogin"] = "Bật đăng nhập bằng mật khẩu",
            ["UnattendedSetBadge"] = "Đã cấu hình mật khẩu cố định",
            ["UnattendedNotSetBadge"] = "Chưa đặt mật khẩu",
            ["RelayOnline"] = "Mesh / Relay trực tuyến",
            ["RelayOffline"] = "LAN / IPv6 trực tiếp sẵn sàng",
            ["ActiveIncoming"] = "Khách đang kết nối",
            ["QuickConnectTitle"] = "KẾT NỐI ĐẾN THIẾT BỊ TỪ XA",
            ["TargetPlaceholder"] = "Nhập STORM ID, IP:Port, [IPv6]:Port hoặc mã mời SC1-...",
            ["ConnectBtn"] = "Kết nối",
            ["DisconnectBtn"] = "Ngắt kết nối",
            ["ConnMethodLabel"] = "Phương thức kết nối",
            ["MethodAuto"] = "Tự động (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Trực tiếp LAN / VPN / IP (Không máy chủ)",
            ["MethodInvite"] = "Mã mời trực tiếp (SC1-... không máy chủ)",
            ["MethodRelay"] = "Relay đám mây / nội bộ (WSS)",
            ["StatusReady"] = "Sẵn sàng. Nhập STORM ID 9 chữ số, IP:Port, IPv6 hoặc mã mời SC1-...",
            ["StatusConnectingDirect"] = "Đang kết nối trực tiếp (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Đang kết nối qua LAN trực tiếp...",
            ["StatusConnectingInvite"] = "Đang kết nối qua mã mời không máy chủ...",
            ["StatusConnectingRelay"] = "Đang kết nối qua STORM CONNECT Relay...",
            ["StatusWaitingConsent"] = "Đang chờ người dùng từ xa chấp thuận...",
            ["StatusDeclinedByHost"] = "Người dùng từ xa đã từ chối kết nối.",
            ["StatusConnectedSimple"] = "Đã kết nối",
            ["StatusIncomingDisabled"] = "Kết nối đến đã bị tắt trên máy từ xa.",
            ["StatusMissingChallenge"] = "Thiếu yêu cầu xác thực từ máy chủ.",
            ["StatusInvalidChallenge"] = "Yêu cầu xác thực không hợp lệ.",
            ["StatusClosedBeforeAuth"] = "Kết nối đã đóng trước khi xác thực.",
            ["StatusInvalidAuthResp"] = "Phản hồi xác thực không hợp lệ.",
            ["StatusWrongPinOrPwd"] = "PIN hoặc mật khẩu sai. Hãy thử lại hoặc chờ chấp thuận.",
            ["StatusWaitingVideo"] = "Đã kết nối. Đang tải hình ảnh màn hình từ xa...",
            ["StatusRelayTimeout"] = "Hết thời gian ghép nối Relay.",
            ["StatusSessionClosed"] = "Phiên đã đóng",
            ["StatusConnectedTo"] = "Đã kết nối tới {0}",
            ["StatusConnected"] = "Đã kết nối",
            ["StatusDisconnected"] = "Đã ngắt kết nối",
            ["StatusConnFailed"] = "Kết nối thất bại",
            ["StatusPeerNoResponse"] = "Thiết bị từ xa không phản hồi (ngoại tuyến).",
            ["StatusConnectFirst"] = "Hãy kết nối tới thiết bị từ xa trước khi gửi tệp.",
            ["StatusWolSent"] = "Đã gửi gói tin Wake-on-LAN",
            ["StatusPwdSaved"] = "Đã lưu mật khẩu cố định (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Đã xóa mật khẩu cố định.",
            ["StatusSavedShot"] = "Đã lưu ảnh chụp màn hình",
            ["ServerlessCardTitle"] = "TRUY CẬP TRỰC TIẾP KHÔNG CẦN MÁY CHỦ",
            ["RefreshNetMap"] = "Làm mới NAT / UPnP",
            ["NotAvailable"] = "Không khả dụng",
            ["LanDevicesTitle"] = "THIẾT BỊ TRONG MẠNG CỤC BỘ (LAN)",
            ["NoLanDevices"] = "Đang quét mạng cục bộ tìm thiết bị STORM CONNECT...",
            ["LiveTelemetry"] = "THÔNG SỐ HIỆU NĂNG TRỰC TIẾP",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "Delta",
            ["LabelRtt"] = "RTT",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Màn hình: Chưa có phiên",
            ["MonitorDisplay"] = "Màn hình {0} ({1}x{2})",
            ["SelectMonitor"] = "Màn hình",
            ["AllMonitors"] = "Tất cả màn hình ({0}x{1})",
            ["AllMonitorsShort"] = "Tất cả màn hình",
            ["BtnMoveWindow"] = "Chuyển cửa sổ màn hình",
            ["TipMoveWindow"] = "Di chuyển cửa sổ từ xa đang hoạt động sang màn hình kế tiếp",
            ["Qual90"] = "90% Rất nét",
            ["Qual75"] = "75% Cân bằng",
            ["Qual55"] = "55% Nhanh",
            ["Qual35"] = "35% Băng thông thấp",
            ["AudioToggle"] = "Âm thanh",
            ["StateOn"] = "Bật",
            ["StateOff"] = "Tắt",
            ["Fullscreen"] = "Toàn màn hình",
            ["CtrlAltDel"] = "Trình quản lý tác vụ",
            ["LockRemote"] = "Khóa PC",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Chụp màn hình",
            ["Chat"] = "Trò chuyện phiên",
            ["ViewerIdle"] = "Chờ",
            ["NoActiveSession"] = "Chưa có phiên điều khiển từ xa. Hãy kết nối từ Bảng điều khiển hoặc Danh bạ.",
            ["DropFilesHint"] = "Kéo & thả tệp vào màn hình từ xa để tải lên ngay",
            ["LocalFiles"] = "MÁY CỤC BỘ",
            ["RemoteFiles"] = "MÁY TỪ XA",
            ["UpFolder"] = "Lên",
            ["Refresh"] = "Làm mới",
            ["Upload"] = "Tải lên",
            ["Download"] = "Tải xuống",
            ["NewFolder"] = "Thư mục mới",
            ["Delete"] = "Xóa",
            ["FileReady"] = "Sẵn sàng truyền tệp (hỗ trợ kéo & thả)",
            ["FileUploading"] = "Đang tải lên",
            ["FileDownloading"] = "Đang tải xuống",
            ["FileError"] = "Lỗi",
            ["ColName"] = "TÊN",
            ["ColSize"] = "KÍCH THƯỚC",
            ["ColModified"] = "ĐÃ SỬA",
            ["ColType"] = "LOẠI",
            ["ColAlias"] = "TÊN THIẾT BỊ",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Máy chủ / Địa chỉ IP",
            ["ColGroup"] = "NHÓM",
            ["ColMac"] = "Địa chỉ MAC (WOL)",
            ["ColAuth"] = "TRUY CẬP",
            ["ColActions"] = "THAO TÁC",
            ["AuthSavedPwd"] = "Mật khẩu đã lưu",
            ["AuthPinOnly"] = "PIN / Chấp thuận",
            ["DefaultGroup"] = "Máy trạm",
            ["DefaultDeviceName"] = "PC từ xa",
            ["AddDevice"] = "Thêm thiết bị",
            ["WakeOnLan"] = "Đánh thức",
            ["DeleteBtn"] = "Xóa",
            ["HintAlias"] = "Tên gợi nhớ",
            ["HintStormId"] = "STORM ID (9 chữ số)",
            ["HintHost"] = "Host / IP / Mã mời SC1",
            ["HintMac"] = "Địa chỉ MAC (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Nhóm",
            ["AddDevicePwdLabel"] = "Mật khẩu truy cập cố định (tùy chọn, tự đăng nhập)",
            ["RelayServerUrl"] = "URL Relay STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Cổng LAN / TCP trực tiếp",
            ["EnableRelay"] = "Bật Relay đám mây dự phòng",
            ["SaveNetworkBtn"] = "Lưu cài đặt mạng",
            ["EmbeddedRelay"] = "Chạy Relay Hub nội bộ trên PC này",
            ["StartHub"] = "Khởi động Hub nội bộ",
            ["StopHub"] = "Dừng Hub nội bộ",
            ["HubStopped"] = "Đã dừng",
            ["HubListening"] = "Đang lắng nghe tại",
            ["DeployNote"] = "Sử dụng thư mục deploy/ (Docker / systemd / Nginx) để chạy relay riêng trên tên miền của bạn.",
            ["UnattendedPwd"] = "Mật khẩu truy cập cố định",
            ["SavePassword"] = "Lưu mật khẩu",
            ["ClearPassword"] = "Xóa",
            ["PermControl"] = "Cho phép điều khiển chuột & bàn phím",
            ["PermClipboard"] = "Cho phép đồng bộ clipboard hai chiều",
            ["PermFiles"] = "Cho phép truyền tệp",
            ["PermAudio"] = "Cho phép truyền âm thanh",
            ["PermSystem"] = "Cho phép thao tác hệ thống (Khóa / Task Manager)",
            ["UiScale"] = "Tỷ lệ giao diện",
            ["AuditLogTitle"] = "NHẬT KÝ KIỂM TOÁN PHIÊN",
            ["ColTime"] = "NGÀY & GIỜ",
            ["ColPeer"] = "ĐỐI TÁC",
            ["ColMode"] = "CHẾ ĐỘ",
            ["ColEvent"] = "SỰ KIỆN",
            ["AuditOutgoingConnected"] = "Đã thiết lập kết nối đi",
            ["AuditIncomingConnected"] = "Đã chấp nhận kết nối đến",
            ["ModeLanDirect"] = "LAN trực tiếp",
            ["ModeDirectIp"] = "IP trực tiếp",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P trực tiếp",
            ["CheckUpdates"] = "Cập nhật",
            ["About"] = "Giới thiệu",
            ["TipLang"] = "Ngôn ngữ giao diện (mọi menu, bảng và chú giải)",
            ["TipTheme"] = "Chuyển đổi giao diện màu sắc",
            ["TipAccent"] = "Chuyển đổi màu nhấn",
            ["TipFont"] = "Chuyển đổi phông chữ giao diện",
            ["TipUpdates"] = "Kiểm tra bản cập nhật trên STORM Portal và GitHub",
            ["TipAbout"] = "Giới thiệu STORM CONNECT",
            ["ConsentTitle"] = "YÊU CẦU KẾT NỐI ĐẾN",
            ["ConsentPermControl"] = "Cho phép điều khiển chuột & bàn phím",
            ["ConsentPermClipboard"] = "Cho phép đồng bộ clipboard",
            ["ConsentPermFiles"] = "Cho phép truyền tệp",
            ["ConsentPermAudio"] = "Cho phép âm thanh",
            ["AcceptFull"] = "Chấp nhận toàn quyền",
            ["AcceptView"] = "Chỉ xem",
            ["Decline"] = "Từ chối",
            ["AuthPromptTitle"] = "XÁC THỰC TỪ XA",
            ["AuthPromptMsg"] = "Nhập mã PIN hoặc mật khẩu cố định (để trống để yêu cầu chấp thuận):",
            ["RememberConnectionChk"] = "Lưu kết nối và mật khẩu (tự đăng nhập lần sau)",
            ["RememberAliasHint"] = "Tên kết nối (Danh bạ)",
            ["Ok"] = "OK",
            ["Cancel"] = "Hủy",
            ["Close"] = "Đóng",
            ["UpdateAvailableTitle"] = "CÓ BẢN CẬP NHẬT MỚI",
            ["UpdateBtn"] = "Cập nhật",
            ["LaterBtn"] = "Để sau",
            ["UpToDateMsg"] = "Bạn đang dùng phiên bản mới nhất",
            ["UpdateNewAvailable"] = "Đã có phiên bản mới.",
            ["AboutDesc"] = "Máy tính từ xa tốc độ cao, đa màn hình, truyền tệp, âm thanh, clipboard, Wake-on-LAN, kết nối trực tiếp không máy chủ và relay mã hóa cho hệ sinh thái STORM.",
            ["TrayRestore"] = "Mở STORM CONNECT",
            ["TrayAbout"] = "Giới thiệu",
            ["TrayExit"] = "Thoát",
            ["AutoOsLang"] = "Hệ thống (Tự động)",
            ["NavGuide"] = "Hướng dẫn",
            ["TipToggleSidebar"] = "Thu gọn / mở rộng thanh bên",
            ["SasFingerprintLabel"] = "Mã bảo mật (SAS)",
            ["SubTabAppearance"] = "Giao diện",
            ["SubTabSecurity"] = "Bảo mật",
            ["SubTabAbout"] = "Giới thiệu",
            ["AboutKpiVersion"] = "Phiên bản",
            ["AboutKpiPlatform"] = "Nền tảng",
            ["AboutKpiProtocol"] = "Giao thức",
            ["AboutKpiMode"] = "Chế độ",
            ["AboutKpiEngine"] = "Engine",
            ["AboutKpiAccess"] = "Quyền",
            ["AboutModeInstalled"] = "Đã cài đặt",
            ["AboutModePortable"] = "Di động",
            ["AboutAccessAdmin"] = "Quản trị viên",
            ["AboutAccessUser"] = "Người dùng",
            ["AboutAckTitle"] = "Lời cảm ơn & Hệ sinh thái",
            ["AboutAckBody"] = "Xây dựng trên .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay và hệ thống thiết kế STORM HYPER VELVET.",
            ["GuideTitle"] = "HƯỚNG DẪN NHANH",
            ["GuideQuickTitle"] = "1. Kết nối nhanh",
            ["GuideQuickBody"] = "Nhập STORM ID 9 chữ số, IP:Port, [IPv6]:Port hoặc mã mời SC1-... Thiết bị LAN tự động xuất hiện.",
            ["GuideAuthTitle"] = "2. Bảo mật & mã SAS",
            ["GuideAuthBody"] = "Mọi phiên đều dùng ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Đối chiếu mã SAS trên cả hai màn hình.",
            ["GuideFilesTitle"] = "3. Quản lý tệp & kéo thả",
            ["GuideFilesBody"] = "Dùng trình quản lý hai khung hoặc kéo tệp trực tiếp lên màn hình từ xa (SHA-256).",
            ["GuideRelayTitle"] = "4. Hub nội bộ & Relay riêng",
            ["GuideRelayBody"] = "Bật hub nội bộ bằng một cú nhấp hoặc triển khai deploy/ bằng Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. Ứng dụng Android",
            ["GuideAndroidBody"] = "Điều khiển di động hỗ trợ thu phóng, đổi màn hình, tải tệp và tự cập nhật.",
            ["FooterReady"] = "Sẵn sàng",
            ["AppearanceNote"] = "Sử dụng thanh chọn phía trên để đổi ngôn ngữ (16 + Tự động), giao diện (9), màu nhấn (13) và phông chữ (11).",
            ["SubTabSystem"] = "Hệ thống",
            ["SubTabBackup"] = "Sao lưu",
            ["AppearancePreviewTitle"] = "XEM TRƯỚC GIAO DIỆN TRỰC TIẾP",
            ["AppearancePreviewHint"] = "Viền vát mỏng 1px, nhãn đậm, nút màu hài hòa và biểu tượng đa sắc.",
            ["PreviewPrimaryBtn"] = "Hành động chính",
            ["PreviewEmeraldBtn"] = "Xác nhận",
            ["PreviewAmberBtn"] = "Chú ý",
            ["PreviewDangerBtn"] = "Ngắt kết nối",
            ["ScaleAuto"] = "Tự động (100%)",
            ["ReducedMotionLabel"] = "Giảm chuyển động (tắt hoạt ảnh)",
            ["SystemGeneralTitle"] = "CHUNG HỆ SINH THÁI STORM",
            ["SystemAppTitle"] = "BẢO MẬT & TRUY CẬP STORM CONNECT",
            ["CloseToTrayLabel"] = "Thu nhỏ vào khay hệ thống khi đóng cửa sổ [X]",
            ["StartMinimizedLabel"] = "Khởi động thu nhỏ vào khay hệ thống",
            ["SyncEcoProfileLabel"] = "Đồng bộ giao diện, màu nhấn, phông chữ, ngôn ngữ và tỷ lệ với STORM",
            ["AutoUpdateIntervalLabel"] = "Chu kỳ tự động kiểm tra cập nhật (giờ)",
            ["OpenDataFolderBtn"] = "Mở thư mục dữ liệu",
            ["BackupOverviewTitle"] = "SAO LƯU VÀ KHÔI PHỤC CẤU HÌNH",
            ["BackupOverviewDesc"] = "Xuất hoặc nhập cài đặt STORM CONNECT dưới dạng JSON. Mật khẩu gắn với máy sẽ tự động được loại trừ.",
            ["BackupLayersTitle"] = "DỮ LIỆU BAO GỒM",
            ["BackupIncludeBook"] = "Danh bạ thiết bị (không gồm mật khẩu đã lưu)",
            ["BackupIncludeAudit"] = "Nhật ký kiểm tra phiên",
            ["BackupExportBtn"] = "Xuất sao lưu JSON",
            ["BackupImportBtn"] = "Nhập sao lưu JSON",
            ["BackupSyncEcoNowBtn"] = "Đồng bộ hồ sơ STORM",
            ["BackupExportedOk"] = "Đã xuất bản sao lưu thành công.",
            ["BackupImportedOk"] = "Đã nhập và áp dụng bản sao lưu.",
            ["BackupImportFailed"] = "Không thể nhập tệp sao lưu.",
            ["EcoProfileSyncedOk"] = "Đã đồng bộ với hồ sơ hệ sinh thái STORM.",
            ["GuideSearchPlaceholder"] = "Tìm kiếm hướng dẫn...",
            ["GuideNoMatches"] = "Không có mục hướng dẫn nào phù hợp.",
            ["DeleteLabel"] = "Xóa",
            ["SendLabel"] = "Gửi",
            ["FooterCenterReady"] = "Kênh E2EE sẵn sàng",
        };

        var l_be = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Хуткасны шматманіторны аддалены працоўны стол, перадача файлаў і безсерверны relay",
            ["NavDashboard"] = "Падключэнне",
            ["NavViewer"] = "Аддаленая сесія",
            ["NavFiles"] = "Файлавы менеджар",
            ["NavAddressBook"] = "Адрасная кніга",
            ["NavNetwork"] = "Сетка і Relay",
            ["NavSettings"] = "Налады і бяспека",
            ["MyStormId"] = "ВАШ STORM ID",
            ["CopyId"] = "Капіраваць ID",
            ["CopyInvite"] = "Капіраваць код запрашэння",
            ["Copied"] = "Скапіравана!",
            ["OneTimePin"] = "АДНАРАЗОВЫ PIN",
            ["RefreshPin"] = "Абнавіць PIN",
            ["IncomingStatus"] = "Уваходны доступ",
            ["EnableUnattendedLogin"] = "Уключыць уваход па паролі",
            ["UnattendedSetBadge"] = "Пастаянны пароль настроены",
            ["UnattendedNotSetBadge"] = "Пароль не зададзены",
            ["RelayOnline"] = "Mesh / Relay у сетцы",
            ["RelayOffline"] = "Прамы LAN / IPv6 гатовы",
            ["ActiveIncoming"] = "Актыўныя госці",
            ["QuickConnectTitle"] = "ПАДКЛЮЧЭННЕ ДА АДДАЛЕНАЙ ПРЫЛАДЫ",
            ["TargetPlaceholder"] = "Увядзіце STORM ID, IP:Port, [IPv6]:Port або код запрашэння SC1-...",
            ["ConnectBtn"] = "Падключыцца",
            ["DisconnectBtn"] = "Адключыцца",
            ["ConnMethodLabel"] = "Спосаб падключэння",
            ["MethodAuto"] = "Аўта (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Прамы LAN / VPN / IP (Без сервера)",
            ["MethodInvite"] = "Прамы код запрашэння (SC1-...)",
            ["MethodRelay"] = "Воблачны / лакальны Relay (WSS)",
            ["StatusReady"] = "Гатова. Увядзіце 9-значны STORM ID, IP:Port, IPv6 або код SC1-...",
            ["StatusConnectingDirect"] = "Прамое падключэнне (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Падключэнне па LAN Direct...",
            ["StatusConnectingInvite"] = "Падключэнне па кодзе запрашэння...",
            ["StatusConnectingRelay"] = "Падключэнне праз STORM CONNECT Relay...",
            ["StatusWaitingConsent"] = "Чаканне пацвярджэння карыстальніка...",
            ["StatusDeclinedByHost"] = "Падключэнне адхілена аддаленым карыстальнікам.",
            ["StatusConnectedSimple"] = "Падключана",
            ["StatusIncomingDisabled"] = "Уваходныя падключэнні адключаны на аддаленым хасце.",
            ["StatusMissingChallenge"] = "Адсутнічае запыт аўтэнтыфікацыі.",
            ["StatusInvalidChallenge"] = "Няправільны запыт аўтэнтыфікацыі.",
            ["StatusClosedBeforeAuth"] = "Злучэнне закрыта да аўтарызацыі.",
            ["StatusInvalidAuthResp"] = "Няправільны адказ аўтарызацыі.",
            ["StatusWrongPinOrPwd"] = "Няправільны PIN або пароль. Паспрабуйце яшчэ або чакайце пацвярджэння.",
            ["StatusWaitingVideo"] = "Падключана. Загрузка выявы экрана...",
            ["StatusRelayTimeout"] = "Час чакання relay выйшаў.",
            ["StatusSessionClosed"] = "Сесія закрыта",
            ["StatusConnectedTo"] = "Падключана да {0}",
            ["StatusConnected"] = "Падключана",
            ["StatusDisconnected"] = "Адключана",
            ["StatusConnFailed"] = "Памылка падключэння",
            ["StatusPeerNoResponse"] = "Аддаленая прылада не адказвае (афлайн).",
            ["StatusConnectFirst"] = "Спачатку падключыцеся да аддаленай прылады.",
            ["StatusWolSent"] = "Пакет Wake-on-LAN адпраўлены",
            ["StatusPwdSaved"] = "Пастаянны пароль захаваны (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Пастаянны пароль ачышчаны.",
            ["StatusSavedShot"] = "Здымак экрана захаваны",
            ["ServerlessCardTitle"] = "ПРАМЫ БЕЗСЕРВЕРНЫ ДОСТУП",
            ["RefreshNetMap"] = "Абнавіць NAT / UPnP",
            ["NotAvailable"] = "Недаступна",
            ["LanDevicesTitle"] = "ЗНОЙДЗЕНА Ў ЛАКАЛЬНАЙ СЕТЦЫ (LAN)",
            ["NoLanDevices"] = "Пошук прылад STORM CONNECT у лакальнай сетцы...",
            ["LiveTelemetry"] = "ТЭЛЕМЕТРЫЯ ПРАДУКЦЫЙНАСЦІ",
            ["UnitMs"] = "мс",
            ["UnitMbps"] = "Мбіт/с",
            ["LabelDelta"] = "Дэльта",
            ["LabelRtt"] = "RTT",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Манітор: няма сесіі",
            ["MonitorDisplay"] = "Манітор {0} ({1}x{2})",
            ["SelectMonitor"] = "Манітор",
            ["AllMonitors"] = "Усе маніторы ({0}x{1})",
            ["AllMonitorsShort"] = "Усе маніторы",
            ["BtnMoveWindow"] = "Перанесці акно на манітор",
            ["TipMoveWindow"] = "Перамясціць актыўнае акно на наступны манітор",
            ["Qual90"] = "90% Ультра",
            ["Qual75"] = "75% Баланс",
            ["Qual55"] = "55% Хутка",
            ["Qual35"] = "35% Эканомія трафіку",
            ["AudioToggle"] = "Гук",
            ["StateOn"] = "Уключана",
            ["StateOff"] = "Выключана",
            ["Fullscreen"] = "На ўвесь экран",
            ["CtrlAltDel"] = "Дыспетчар задач",
            ["LockRemote"] = "Блакіраваць ПК",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Здымак",
            ["Chat"] = "Чат сесіі",
            ["ViewerIdle"] = "Чаканне",
            ["NoActiveSession"] = "Няма актыўнай сесіі. Падключыцеся праз панэль або адрасную кнігу.",
            ["DropFilesHint"] = "Перацягніце файлы сюды для імгненнай адпраўкі",
            ["LocalFiles"] = "ЛАКАЛЬНЫ КАМП'ЮТАР",
            ["RemoteFiles"] = "АДДАЛЕНЫ КАМП'ЮТАР",
            ["UpFolder"] = "Уверх",
            ["Refresh"] = "Абнавіць",
            ["Upload"] = "Загрузіць",
            ["Download"] = "Спампаваць",
            ["NewFolder"] = "Новая папка",
            ["Delete"] = "Выдаліць",
            ["FileReady"] = "Гатова да перадачы файлаў (Drag & Drop)",
            ["FileUploading"] = "Адпраўка",
            ["FileDownloading"] = "Загрузка",
            ["FileError"] = "Памылка",
            ["ColName"] = "ІМЯ",
            ["ColSize"] = "ПАМЕР",
            ["ColModified"] = "ЗМЕНЕНА",
            ["ColType"] = "ТЫП",
            ["ColAlias"] = "ПРЫЛАДА",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Хост / IP-адрас",
            ["ColGroup"] = "ГРУПА",
            ["ColMac"] = "MAC-адрас (WOL)",
            ["ColAuth"] = "ДОСТУП",
            ["ColActions"] = "ДЗЕЯННІ",
            ["AuthSavedPwd"] = "Захаваны пароль",
            ["AuthPinOnly"] = "PIN / Пацвярджэнне",
            ["DefaultGroup"] = "Працоўныя станцыі",
            ["DefaultDeviceName"] = "Аддалены ПК",
            ["AddDevice"] = "Дадаць прыладу",
            ["WakeOnLan"] = "Абудзіць",
            ["DeleteBtn"] = "Выдаліць",
            ["HintAlias"] = "Назва прылады",
            ["HintStormId"] = "STORM ID (9 лічбаў)",
            ["HintHost"] = "Host / IP / Код SC1",
            ["HintMac"] = "MAC-адрас (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Група",
            ["AddDevicePwdLabel"] = "Пастаянны пароль (неабавязкова, аўтаўваход без PIN)",
            ["RelayServerUrl"] = "URL Relay STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Прамы порт LAN / TCP",
            ["EnableRelay"] = "Уключыць воблачны Relay",
            ["SaveNetworkBtn"] = "Захаваць сеткавыя налады",
            ["EmbeddedRelay"] = "Запусціць убудаваны Relay Hub на гэтым ПК",
            ["StartHub"] = "Запусціць лакальны Hub",
            ["StopHub"] = "Спыніць лакальны Hub",
            ["HubStopped"] = "Спынена",
            ["HubListening"] = "Слухае на",
            ["DeployNote"] = "Выкарыстоўвайце папку deploy/ (Docker / systemd / Nginx) для свайго сервера relay.",
            ["UnattendedPwd"] = "Пароль пастаяннага доступу",
            ["SavePassword"] = "Захаваць пароль",
            ["ClearPassword"] = "Ачысціць",
            ["PermControl"] = "Дазволіць кіраванне мышшу і клавіятурай",
            ["PermClipboard"] = "Дазволіць сінхранізацыю буфера абмену",
            ["PermFiles"] = "Дазволіць перадачу файлаў",
            ["PermAudio"] = "Дазволіць перадачу гуку",
            ["PermSystem"] = "Дазволіць сістэмныя дзеянні",
            ["UiScale"] = "Маштаб інтэрфейсу",
            ["AuditLogTitle"] = "ЖУРНАЛ АЎДЫТУ СЕСІЙ",
            ["ColTime"] = "ДАТА І ЧАС",
            ["ColPeer"] = "ПРЫЛАДА",
            ["ColMode"] = "РЭЖЫМ",
            ["ColEvent"] = "ПАДЗЕЯ",
            ["AuditOutgoingConnected"] = "Усталявана выходнае злучэнне",
            ["AuditIncomingConnected"] = "Прынята ўваходнае злучэнне",
            ["ModeLanDirect"] = "LAN Прамое",
            ["ModeDirectIp"] = "Прамы IP",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P Прамое",
            ["CheckUpdates"] = "Абнаўленні",
            ["About"] = "Аб праграме",
            ["TipLang"] = "Мова інтэрфейсу",
            ["TipTheme"] = "Пераключыць тэму афармлення",
            ["TipAccent"] = "Пераключыць колер акцэнту",
            ["TipFont"] = "Пераключыць шрыфт інтэрфейсу",
            ["TipUpdates"] = "Праверыць абнаўленні на STORM Portal і GitHub",
            ["TipAbout"] = "Аб праграме STORM CONNECT",
            ["ConsentTitle"] = "ЗАПЫТ НА ЎВАХОДНАЕ ПАДКЛЮЧЭННЕ",
            ["ConsentPermControl"] = "Дазволіць кіраванне мышшу і клавіятурай",
            ["ConsentPermClipboard"] = "Дазволіць буфер абмену",
            ["ConsentPermFiles"] = "Дазволіць перадачу файлаў",
            ["ConsentPermAudio"] = "Дазволіць гук",
            ["AcceptFull"] = "Прыняць поўны доступ",
            ["AcceptView"] = "Толькі прагляд",
            ["Decline"] = "Адхіліць",
            ["AuthPromptTitle"] = "АДДАЛЕНАЯ АЎТЭНТЫФІКАЦЫЯ",
            ["AuthPromptMsg"] = "Увядзіце PIN або пастаянны пароль (пуста для запыту пацвярджэння):",
            ["RememberConnectionChk"] = "Захаваць падключэнне і пароль",
            ["RememberAliasHint"] = "Назва падключэння (Адрасная кніга)",
            ["Ok"] = "OK",
            ["Cancel"] = "Адмена",
            ["Close"] = "Закрыць",
            ["UpdateAvailableTitle"] = "ДАСТУПНА АБНАЎЛЕННЕ",
            ["UpdateBtn"] = "Абнавіць",
            ["LaterBtn"] = "Пазней",
            ["UpToDateMsg"] = "Усталявана апошняя версія",
            ["UpdateNewAvailable"] = "Даступны новы выпуск.",
            ["AboutDesc"] = "Хуткасны аддалены працоўны стол, шматманіторная трансляцыя, файлавы менеджар, гук, буфер абмену, Wake-on-LAN і зашыфраваны relay экасістэмы STORM.",
            ["TrayRestore"] = "Адкрыць STORM CONNECT",
            ["TrayAbout"] = "Аб праграме",
            ["TrayExit"] = "Выхад",
            ["AutoOsLang"] = "Сістэмная (Аўта)",
            ["NavGuide"] = "Інструкцыя",
            ["TipToggleSidebar"] = "Згарнуць або разгарнуць панэль",
            ["SasFingerprintLabel"] = "Код бяспекі (SAS)",
            ["SubTabAppearance"] = "Афармленне",
            ["SubTabSecurity"] = "Бяспека",
            ["SubTabAbout"] = "Аб праграме",
            ["AboutKpiVersion"] = "Версія",
            ["AboutKpiPlatform"] = "Платформа",
            ["AboutKpiProtocol"] = "Пратакол",
            ["AboutKpiMode"] = "Рэжым",
            ["AboutKpiEngine"] = "Рухавік",
            ["AboutKpiAccess"] = "Доступ",
            ["AboutModeInstalled"] = "Усталявана",
            ["AboutModePortable"] = "Партатыўная",
            ["AboutAccessAdmin"] = "Адміністратар",
            ["AboutAccessUser"] = "Звычайны",
            ["AboutAckTitle"] = "Падзякі і экасістэма",
            ["AboutAckBody"] = "Створана на .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay і дызайн-сістэме STORM HYPER VELVET.",
            ["GuideTitle"] = "КАРОТКАЯ ІНСТРУКЦЫЯ",
            ["GuideQuickTitle"] = "1. Хуткае падключэнне",
            ["GuideQuickBody"] = "Увядзіце 9-значны STORM ID, IP:Port, [IPv6]:Port або код SC1-... Прылады LAN з'яўляюцца аўтаматычна.",
            ["GuideAuthTitle"] = "2. Бяспека і код SAS",
            ["GuideAuthBody"] = "Кожная сесія абаронена ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Зверце код SAS на абодвух экранах.",
            ["GuideFilesTitle"] = "3. Файлавы менеджар",
            ["GuideFilesBody"] = "Выкарыстоўвайце двухпанэльны менеджар або перацягвайце файлы прама на экран (SHA-256).",
            ["GuideRelayTitle"] = "4. Убудаваны хаб і свой Relay",
            ["GuideRelayBody"] = "Запусціце лакальны хаб адным клікам або разгарніце deploy/ праз Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. Кліент Android",
            ["GuideAndroidBody"] = "Мабільнае кіраванне з маштабаваннем, зменай манітораў, загрузкамі і аўтаабнаўленнем.",
            ["FooterReady"] = "Гатовы",
            ["AppearanceNote"] = "Выкарыстоўвайце селектары ў шапцы для змены мовы (16 + Аўта), тэмы (9), акцэнту (13) і шрыфту (11).",
            ["SubTabSystem"] = "Сістэма",
            ["SubTabBackup"] = "Рэзервовая копія",
            ["AppearancePreviewTitle"] = "ЖЫВЫ ПЕРАДПРАГЛЯД АФАРМЛЕННЯ",
            ["AppearancePreviewHint"] = "Тонкая 1px агранка палёў, тлустыя подпісы, гарманічныя кнопкі і каляровыя іконкі.",
            ["PreviewPrimaryBtn"] = "Асноўнае дзеянне",
            ["PreviewEmeraldBtn"] = "Пацвердзіць",
            ["PreviewAmberBtn"] = "Увага",
            ["PreviewDangerBtn"] = "Адключыць",
            ["ScaleAuto"] = "Аўтаматычна (100%)",
            ["ReducedMotionLabel"] = "Зменшыць рух (адключыць анімацыі)",
            ["SystemGeneralTitle"] = "АГУЛЬНАЕ STORM",
            ["SystemAppTitle"] = "УНІКАЛЬНАЕ STORM CONNECT",
            ["CloseToTrayLabel"] = "Згортваць у сістэмны трэй пры закрыцці акна [X]",
            ["StartMinimizedLabel"] = "Запускаць згорнутым у сістэмны трэй",
            ["SyncEcoProfileLabel"] = "Сінхранізаваць тэму, акцэнт, шрыфт, мову і маштаб з экасістэмай STORM",
            ["AutoUpdateIntervalLabel"] = "Інтэрвал праверкі абнаўленняў (гадзін)",
            ["OpenDataFolderBtn"] = "Адкрыць папку даных",
            ["BackupOverviewTitle"] = "РЭЗЕРВОВАЯ КОПІЯ І АДНАЎЛЕННЕ",
            ["BackupOverviewDesc"] = "Экспарт і імпарт налад STORM CONNECT у JSON. Лакальныя паролі і сакрэтныя ключы выключаюцца.",
            ["BackupLayersTitle"] = "СКЛАД ДАНЫХ",
            ["BackupIncludeBook"] = "Адрасная кніга (без захаваных пароляў)",
            ["BackupIncludeAudit"] = "Журнал аўдыту сесій",
            ["BackupExportBtn"] = "Экспарт у JSON",
            ["BackupImportBtn"] = "Імпарт з JSON",
            ["BackupSyncEcoNowBtn"] = "Сінхранізацыя профілю STORM",
            ["BackupExportedOk"] = "Рэзервовая копія паспяхова захавана.",
            ["BackupImportedOk"] = "Рэзервовая копія імпартавана і прыменена.",
            ["BackupImportFailed"] = "Не ўдалося імпартаваць файл копіі.",
            ["EcoProfileSyncedOk"] = "Профіль сінхранізаваны з экасістэмай STORM.",
            ["GuideSearchPlaceholder"] = "Пошук па інструкцыі...",
            ["GuideNoMatches"] = "Па запыце раздзелы не знойдзены.",
            ["DeleteLabel"] = "Выдаліць",
            ["SendLabel"] = "Адправіць",
            ["FooterCenterReady"] = "Канал E2EE гатовы",
        };

        var l_ru = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Высокоскоростной многомониторный удалённый рабочий стол, файлы и прямая связь без сервера",
            ["NavDashboard"] = "Подключение",
            ["NavViewer"] = "Удалённый экран",
            ["NavFiles"] = "Файловый менеджер",
            ["NavAddressBook"] = "Адресная книга",
            ["NavNetwork"] = "Сеть и ретранслятор",
            ["NavSettings"] = "Настройки и защита",
            ["MyStormId"] = "ВАШ STORM ID",
            ["CopyId"] = "Копировать ID",
            ["CopyInvite"] = "Копировать код доступа",
            ["Copied"] = "Скопировано!",
            ["OneTimePin"] = "ОДНОРАЗОВЫЙ PIN",
            ["RefreshPin"] = "Обновить PIN",
            ["IncomingStatus"] = "Входящий доступ",
            ["EnableUnattendedLogin"] = "Включить вход по постоянному паролю",
            ["UnattendedSetBadge"] = "Постоянный пароль задан",
            ["UnattendedNotSetBadge"] = "Пароль не задан",
            ["RelayOnline"] = "Сеть без сервера / Онлайн",
            ["RelayOffline"] = "Прямой режим (без сервера)",
            ["ActiveIncoming"] = "Активные гости",
            ["QuickConnectTitle"] = "ПОДКЛЮЧЕНИЕ К УДАЛЁННОМУ УСТРОЙСТВУ",
            ["TargetPlaceholder"] = "STORM ID, IP:Порт, [IPv6]:Порт или код SC1-...",
            ["ConnectBtn"] = "Подключиться",
            ["DisconnectBtn"] = "Отключить",
            ["ConnMethodLabel"] = "Метод подключения",
            ["MethodAuto"] = "Авто (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Прямой LAN / VPN / IP (без сервера)",
            ["MethodInvite"] = "Код приглашения (SC1-... без сервера)",
            ["MethodRelay"] = "Облачный / локальный ретранслятор (WSS)",
            ["StatusReady"] = "Готово. Введите 9-значный STORM ID, IP:Порт, IPv6 или код приглашения SC1-...",
            ["StatusConnectingDirect"] = "Прямое подключение (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Подключение по локальной сети (LAN Direct)...",
            ["StatusConnectingInvite"] = "Подключение по прямому коду приглашения (без сервера)...",
            ["StatusConnectingRelay"] = "Подключение через ретранслятор STORM CONNECT...",
            ["StatusWaitingConsent"] = "Ожидание подтверждения от удалённого пользователя...",
            ["StatusDeclinedByHost"] = "Подключение отклонено удалённым пользователем.",
            ["StatusConnectedSimple"] = "Подключено",
            ["StatusIncomingDisabled"] = "Входящие подключения отключены на удалённом ПК.",
            ["StatusMissingChallenge"] = "Удалённый ПК не прислал запрос авторизации.",
            ["StatusInvalidChallenge"] = "Некорректный запрос авторизации.",
            ["StatusClosedBeforeAuth"] = "Соединение закрыто до завершения авторизации.",
            ["StatusInvalidAuthResp"] = "Некорректный ответ авторизации.",
            ["StatusWrongPinOrPwd"] = "Неверный PIN или пароль. Попробуйте снова или дождитесь подтверждения на сервере.",
            ["StatusWaitingVideo"] = "Подключено. Загрузка изображения удалённого экрана...",
            ["StatusRelayTimeout"] = "Истекло время ожидания сопряжения через ретранслятор.",
            ["StatusSessionClosed"] = "Сессия завершена",
            ["StatusConnectedTo"] = "Подключено к {0}",
            ["StatusConnected"] = "Подключено",
            ["StatusDisconnected"] = "Отключено",
            ["StatusConnFailed"] = "Ошибка подключения",
            ["StatusPeerNoResponse"] = "Удалённое устройство не отвечает (не в сети или не запущено).",
            ["StatusConnectFirst"] = "Сначала подключитесь к устройству для передачи файлов.",
            ["StatusWolSent"] = "Пакет Wake-on-LAN отправлен на",
            ["StatusPwdSaved"] = "Пароль постоянного доступа сохранён (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Пароль постоянного доступа сброшен.",
            ["StatusSavedShot"] = "Снимок экрана сохранён",
            ["ServerlessCardTitle"] = "ПРЯМОЙ ДОСТУП БЕЗ СЕРВЕРА (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "Обновить NAT / UPnP",
            ["NotAvailable"] = "Недоступно",
            ["LanDevicesTitle"] = "ОБНАРУЖЕННЫЕ УСТРОЙСТВА В ЛОКАЛЬНОЙ СЕТИ (LAN)",
            ["NoLanDevices"] = "Поиск устройств STORM CONNECT в локальной сети...",
            ["LiveTelemetry"] = "ЖИВАЯ ТЕЛЕМЕТРИЯ ПРОИЗВОДИТЕЛЬНОСТИ",
            ["UnitMs"] = "мс",
            ["UnitMbps"] = "Мбит/с",
            ["LabelDelta"] = "Дельта",
            ["LabelRtt"] = "Пинг",
            ["LabelFps"] = "Кадр/с",
            ["MonitorNone"] = "Монитор: нет активной сессии",
            ["MonitorDisplay"] = "Монитор {0} ({1}x{2})",
            ["SelectMonitor"] = "Монитор",
            ["AllMonitors"] = "Все мониторы ({0}x{1})",
            ["AllMonitorsShort"] = "Все мониторы",
            ["BtnMoveWindow"] = "Перенести окно на монитор",
            ["TipMoveWindow"] = "Перенести активное окно на удалённом ПК на следующий монитор",
            ["Qual90"] = "90% Ультра",
            ["Qual75"] = "75% Баланс",
            ["Qual55"] = "55% Быстро",
            ["Qual35"] = "35% Экономия трафика",
            ["AudioToggle"] = "Звук",
            ["StateOn"] = "Включено",
            ["StateOff"] = "Выключено",
            ["Fullscreen"] = "Во весь экран",
            ["CtrlAltDel"] = "Диспетчер задач",
            ["LockRemote"] = "Блокировка",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Снимок",
            ["Chat"] = "Чат сессии",
            ["ViewerIdle"] = "Ожидание",
            ["NoActiveSession"] = "Нет активной удалённой сессии. Подключитесь с главного экрана или из Адресной книги.",
            ["DropFilesHint"] = "Перетащите файлы прямо на удалённый экран для мгновенной отправки",
            ["LocalFiles"] = "ЛОКАЛЬНЫЙ КОМПЬЮТЕР",
            ["RemoteFiles"] = "УДАЛЁННЫЙ КОМПЬЮТЕР",
            ["UpFolder"] = "Вверх",
            ["Refresh"] = "Обновить",
            ["Upload"] = "Отправить",
            ["Download"] = "Скачать",
            ["NewFolder"] = "Новая папка",
            ["Delete"] = "Удалить",
            ["FileReady"] = "Готово к передаче файлов (поддерживается Drag-and-Drop)",
            ["FileUploading"] = "Отправка",
            ["FileDownloading"] = "Скачивание",
            ["FileError"] = "Ошибка",
            ["ColName"] = "ИМЯ",
            ["ColSize"] = "РАЗМЕР",
            ["ColModified"] = "ИЗМЕНЁН",
            ["ColType"] = "ТИП",
            ["ColAlias"] = "НАЗВАНИЕ",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Хост / IP-адрес",
            ["ColGroup"] = "ГРУППА",
            ["ColMac"] = "MAC-адрес (WOL)",
            ["ColAuth"] = "ДОСТУП",
            ["ColActions"] = "ДЕЙСТВИЯ",
            ["AuthSavedPwd"] = "Пароль сохранён",
            ["AuthPinOnly"] = "PIN / Запрос",
            ["DefaultGroup"] = "Рабочие ПК",
            ["DefaultDeviceName"] = "Удалённый ПК",
            ["AddDevice"] = "Добавить устройство",
            ["WakeOnLan"] = "Разбудить",
            ["DeleteBtn"] = "Удалить",
            ["HintAlias"] = "Название устройства",
            ["HintStormId"] = "STORM ID (9 цифр)",
            ["HintHost"] = "Хост / IP / Код SC1-...",
            ["HintMac"] = "MAC-адрес (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Группа",
            ["AddDevicePwdLabel"] = "Пароль постоянного доступа (опционально, вход без PIN)",
            ["RelayServerUrl"] = "Адрес ретранслятора STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Прямой порт LAN / TCP",
            ["EnableRelay"] = "Использовать облачный ретранслятор",
            ["SaveNetworkBtn"] = "Сохранить настройки сети",
            ["EmbeddedRelay"] = "Встроенный командный ретранслятор на этом ПК",
            ["StartHub"] = "Запустить узел",
            ["StopHub"] = "Остановить узел",
            ["HubStopped"] = "Остановлен",
            ["HubListening"] = "Активен на",
            ["DeployNote"] = "Используйте папку deploy/ (Docker / systemd / Nginx) для развёртывания собственного узла на вашем сервере.",
            ["UnattendedPwd"] = "Пароль постоянного неконтролируемого доступа",
            ["SavePassword"] = "Сохранить пароль",
            ["ClearPassword"] = "Сбросить",
            ["PermControl"] = "Разрешить управление мышью и клавиатурой",
            ["PermClipboard"] = "Разрешить синхронизацию буфера обмена",
            ["PermFiles"] = "Разрешить передачу файлов",
            ["PermAudio"] = "Разрешить передачу звука",
            ["PermSystem"] = "Разрешить системные команды (Блокировка / Диспетчер)",
            ["UiScale"] = "Масштаб интерфейса",
            ["AuditLogTitle"] = "ЖУРНАЛ БЕЗОПАСНОСТИ И ПОДКЛЮЧЕНИЙ",
            ["ColTime"] = "ДАТА И ВРЕМЯ",
            ["ColPeer"] = "УСТРОЙСТВО",
            ["ColMode"] = "КАНАЛ",
            ["ColEvent"] = "СОБЫТИЕ",
            ["AuditOutgoingConnected"] = "Исходящее подключение установлено",
            ["AuditIncomingConnected"] = "Входящее подключение принято",
            ["ModeLanDirect"] = "Локальная сеть",
            ["ModeDirectIp"] = "Прямой IP",
            ["ModeWssRelay"] = "Ретранслятор WSS",
            ["ModeP2pUdp"] = "Прямой P2P",
            ["CheckUpdates"] = "Обновления",
            ["About"] = "О программе",
            ["TipLang"] = "Язык интерфейса (меню, таблицы, подсказки)",
            ["TipTheme"] = "Динамическое переключение темы оформления",
            ["TipAccent"] = "Динамическое переключение цвета акцента",
            ["TipFont"] = "Динамическое переключение шрифта интерфейса",
            ["TipUpdates"] = "Проверить обновления на портале STORM и GitHub",
            ["TipAbout"] = "Информация о программе STORM CONNECT",
            ["ConsentTitle"] = "ЗАПРОС ВХОДЯЩЕГО ПОДКЛЮЧЕНИЯ",
            ["ConsentPermControl"] = "Разрешить управление мышью и клавиатурой",
            ["ConsentPermClipboard"] = "Разрешить обмен буфером обмена",
            ["ConsentPermFiles"] = "Разрешить передачу файлов",
            ["ConsentPermAudio"] = "Разрешить передачу звука",
            ["AcceptFull"] = "Разрешить управление",
            ["AcceptView"] = "Только просмотр",
            ["Decline"] = "Отклонить",
            ["AuthPromptTitle"] = "АВТОРИЗАЦИЯ ПОДКЛЮЧЕНИЯ",
            ["AuthPromptMsg"] = "Введите PIN или постоянный пароль (оставьте пустым для запроса подтверждения):",
            ["RememberConnectionChk"] = "Сохранить подключение и пароль (вход без PIN)",
            ["RememberAliasHint"] = "Название устройства (Адресная книга)",
            ["Ok"] = "ОК",
            ["Cancel"] = "Отмена",
            ["Close"] = "Закрыть",
            ["UpdateAvailableTitle"] = "ДОСТУПНО ОБНОВЛЕНИЕ",
            ["UpdateBtn"] = "Обновить",
            ["LaterBtn"] = "Позже",
            ["UpToDateMsg"] = "У вас установлена актуальная версия",
            ["UpdateNewAvailable"] = "Доступна новая версия.",
            ["AboutDesc"] = "Быстрый удалённый рабочий стол, многомониторный захват DXGI, передача файлов, звук, буфер обмена, Wake-on-LAN, прямое подключение без сервера (LAN/VPN/IPv6/UPnP/STUN/SC1) и собственный шифрованный ретранслятор экосистемы STORM.",
            ["TrayRestore"] = "Развернуть STORM CONNECT",
            ["TrayAbout"] = "О программе",
            ["TrayExit"] = "Выход",
            ["AutoOsLang"] = "Системный (Авто)",
            ["NavGuide"] = "Инструкция",
            ["TipToggleSidebar"] = "Свернуть или развернуть панель",
            ["SasFingerprintLabel"] = "Код безопасности (SAS)",
            ["SubTabAppearance"] = "Оформление",
            ["SubTabSecurity"] = "Безопасность",
            ["SubTabAbout"] = "О программе",
            ["AboutKpiVersion"] = "Версия",
            ["AboutKpiPlatform"] = "Платформа",
            ["AboutKpiProtocol"] = "Протокол",
            ["AboutKpiMode"] = "Режим",
            ["AboutKpiEngine"] = "Движок",
            ["AboutKpiAccess"] = "Доступ",
            ["AboutModeInstalled"] = "Установлена",
            ["AboutModePortable"] = "Портативная",
            ["AboutAccessAdmin"] = "Администратор",
            ["AboutAccessUser"] = "Обычный",
            ["AboutAckTitle"] = "Благодарности и экосистема",
            ["AboutAckBody"] = "Создано на .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay и дизайн-системе STORM HYPER VELVET.",
            ["GuideTitle"] = "КРАТКАЯ ИНСТРУКЦИЯ",
            ["GuideQuickTitle"] = "1. Быстрое подключение (LAN / IPv6 / Serverless Mesh)",
            ["GuideQuickBody"] = "Введите 9-значный STORM ID, IP:Port, [IPv6]:Port или код приглашения SC1-... на вкладке Подключение. Устройства в локальной сети отображаются автоматически.",
            ["GuideAuthTitle"] = "2. Безопасность, код SAS и двойная авторизация",
            ["GuideAuthBody"] = "Каждая сессия защищена ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Сверьте код SAS на обоих экранах. Доступны одноразовый PIN, подтверждение на хосте и постоянный пароль под защитой DPAPI.",
            ["GuideFilesTitle"] = "3. Файловый менеджер и Drag-and-Drop",
            ["GuideFilesBody"] = "Используйте двухпанельный менеджер или перетаскивайте файлы прямо на экран удалённого ПК. Передача идёт потоками по 256 КБ с проверкой SHA-256.",
            ["GuideRelayTitle"] = "4. Встроенный хаб и свой Relay-сервер",
            ["GuideRelayBody"] = "Запустите локальный командный узел в один клик во вкладке Сеть и ретранслятор или разверните собственный TLS-relay через Docker / systemd / Nginx из папки deploy/.",
            ["GuideAndroidTitle"] = "5. Мобильный клиент Android",
            ["GuideAndroidBody"] = "Подключайтесь с Android с масштабированием щипком, переключением мониторов, загрузками в /storage/emulated/0/STORM CONNECT/downloads и встроенным автообновлением.",
            ["FooterReady"] = "Готов",
            ["AppearanceNote"] = "Используйте верхнюю панель для переключения языка (16 + Авто), темы (9), акцента (13) и шрифта (11) без перезапуска.",
            ["SubTabSystem"] = "Система",
            ["SubTabBackup"] = "Резервная копия",
            ["AppearancePreviewTitle"] = "ЖИВОЙ ПРЕДПРОСМОТР ОФОРМЛЕНИЯ",
            ["AppearancePreviewHint"] = "Тонкая 1px огранка полей, жирные названия полей, гармоничные кнопки и цветные иконки Закона 61.",
            ["PreviewPrimaryBtn"] = "Основное действие",
            ["PreviewEmeraldBtn"] = "Подтвердить",
            ["PreviewAmberBtn"] = "Внимание",
            ["PreviewDangerBtn"] = "Отключить",
            ["ScaleAuto"] = "Авто (100%)",
            ["ReducedMotionLabel"] = "Уменьшение движения (отключить анимации авроры)",
            ["SystemGeneralTitle"] = "ОБЩЕЕ STORM",
            ["SystemAppTitle"] = "УНИКАЛЬНОЕ STORM CONNECT",
            ["CloseToTrayLabel"] = "Сворачивать в системный трей при закрытии окна [X]",
            ["StartMinimizedLabel"] = "Запускать свернутым в системный трей",
            ["SyncEcoProfileLabel"] = "Синхронизировать тему, акцент, шрифт, язык и масштаб с экосистемой STORM",
            ["AutoUpdateIntervalLabel"] = "Интервал автопроверки обновлений (часов)",
            ["OpenDataFolderBtn"] = "Открыть папку данных",
            ["BackupOverviewTitle"] = "РЕЗЕРВНАЯ КОПИЯ И ВОССТАНОВЛЕНИЕ",
            ["BackupOverviewDesc"] = "Экспорт и импорт настроек STORM CONNECT в JSON. Привязанные к ПК пароли и секретные ключи автоматически исключаются.",
            ["BackupLayersTitle"] = "СОСТАВ ДАННЫХ",
            ["BackupIncludeBook"] = "Адресная книга (без сохраненных паролей)",
            ["BackupIncludeAudit"] = "Журнал аудита сессий",
            ["BackupExportBtn"] = "Экспорт в JSON",
            ["BackupImportBtn"] = "Импорт из JSON",
            ["BackupSyncEcoNowBtn"] = "Синхронизация профиля STORM",
            ["BackupExportedOk"] = "Резервная копия успешно сохранена.",
            ["BackupImportedOk"] = "Резервная копия импортирована и применена.",
            ["BackupImportFailed"] = "Не удалось импортировать файл резервной копии.",
            ["EcoProfileSyncedOk"] = "Профиль синхронизирован с экосистемой STORM.",
            ["GuideSearchPlaceholder"] = "Поиск по инструкции...",
            ["GuideNoMatches"] = "По вашему запросу разделы инструкции не найдены.",
            ["DeleteLabel"] = "Удалить",
            ["SendLabel"] = "Отправить",
            ["FooterCenterReady"] = "Защищенный канал готов",
        };

        var l_uk = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "Високошвидкісний багатомоніторний віддалений робочий стіл, файли та безсерверний relay",
            ["NavDashboard"] = "Підключення",
            ["NavViewer"] = "Віддалена сесія",
            ["NavFiles"] = "Файловий менеджер",
            ["NavAddressBook"] = "Адресна книга",
            ["NavNetwork"] = "Мережа і Relay",
            ["NavSettings"] = "Налаштування і безпека",
            ["MyStormId"] = "ВАШ STORM ID",
            ["CopyId"] = "Копіювати ID",
            ["CopyInvite"] = "Копіювати код запрошення",
            ["Copied"] = "Скопійовано!",
            ["OneTimePin"] = "ОДНОРАЗОВИЙ PIN",
            ["RefreshPin"] = "Оновити PIN",
            ["IncomingStatus"] = "Вхідний доступ",
            ["EnableUnattendedLogin"] = "Увімкнути вхід за паролем",
            ["UnattendedSetBadge"] = "Постійний пароль налаштовано",
            ["UnattendedNotSetBadge"] = "Пароль не задано",
            ["RelayOnline"] = "Mesh / Relay онлайн",
            ["RelayOffline"] = "Прямий LAN / IPv6 готовий",
            ["ActiveIncoming"] = "Активні гості",
            ["QuickConnectTitle"] = "ПІДКЛЮЧЕННЯ ДО ВІДДАЛЕНОГО ПРИСТРОЮ",
            ["TargetPlaceholder"] = "Введіть STORM ID, IP:Port, [IPv6]:Port або код запрошення SC1-...",
            ["ConnectBtn"] = "Підключитися",
            ["DisconnectBtn"] = "Відключитися",
            ["ConnMethodLabel"] = "Спосіб підключення",
            ["MethodAuto"] = "Авто (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "Прямий LAN / VPN / IP (Без сервера)",
            ["MethodInvite"] = "Прямий код запрошення (SC1-...)",
            ["MethodRelay"] = "Хмарний / локальний Relay (WSS)",
            ["StatusReady"] = "Готово. Введіть 9-значний STORM ID, IP:Port, IPv6 або код SC1-...",
            ["StatusConnectingDirect"] = "Пряме підключення (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "Підключення через LAN Direct...",
            ["StatusConnectingInvite"] = "Підключення за кодом запрошення...",
            ["StatusConnectingRelay"] = "Підключення через STORM CONNECT Relay...",
            ["StatusWaitingConsent"] = "Очікування підтвердження віддаленого користувача...",
            ["StatusDeclinedByHost"] = "Підключення відхилено віддаленим користувачем.",
            ["StatusConnectedSimple"] = "Підключено",
            ["StatusIncomingDisabled"] = "Вхідні підключення вимкнено на віддаленому хості.",
            ["StatusMissingChallenge"] = "Відсутній запит автентифікації.",
            ["StatusInvalidChallenge"] = "Недійсний запит автентифікації.",
            ["StatusClosedBeforeAuth"] = "З'єднання закрито до авторизації.",
            ["StatusInvalidAuthResp"] = "Недійсна відповідь авторизації.",
            ["StatusWrongPinOrPwd"] = "Невірний PIN або пароль. Спробуйте ще раз або чекайте підтвердження.",
            ["StatusWaitingVideo"] = "Підключено. Завантаження зображення екрана...",
            ["StatusRelayTimeout"] = "Час очікування relay вичерпано.",
            ["StatusSessionClosed"] = "Сесію закрито",
            ["StatusConnectedTo"] = "Підключено до {0}",
            ["StatusConnected"] = "Підключено",
            ["StatusDisconnected"] = "Відключено",
            ["StatusConnFailed"] = "Помилка підключення",
            ["StatusPeerNoResponse"] = "Віддалений пристрій не відповідає (офлайн).",
            ["StatusConnectFirst"] = "Спочатку підключіться до віддаленого пристрою.",
            ["StatusWolSent"] = "Пакет Wake-on-LAN надіслано",
            ["StatusPwdSaved"] = "Постійний пароль збережено (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "Постійний пароль очищено.",
            ["StatusSavedShot"] = "Знімок екрана збережено",
            ["ServerlessCardTitle"] = "ПРЯМИЙ БЕЗСЕРВЕРНИЙ ДОСТУП",
            ["RefreshNetMap"] = "Оновити NAT / UPnP",
            ["NotAvailable"] = "Недоступно",
            ["LanDevicesTitle"] = "ЗНАЙДЕНО В ЛОКАЛЬНІЙ МЕРЕЖІ (LAN)",
            ["NoLanDevices"] = "Пошук пристроїв STORM CONNECT у локальній мережі...",
            ["LiveTelemetry"] = "ТЕЛЕМЕТРІЯ ПРОДУКТИВНОСТІ",
            ["UnitMs"] = "мс",
            ["UnitMbps"] = "Мбіт/с",
            ["LabelDelta"] = "Дельта",
            ["LabelRtt"] = "RTT",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "Монітор: немає сесії",
            ["MonitorDisplay"] = "Монітор {0} ({1}x{2})",
            ["SelectMonitor"] = "Монітор",
            ["AllMonitors"] = "Усі монітори ({0}x{1})",
            ["AllMonitorsShort"] = "Усі монітори",
            ["BtnMoveWindow"] = "Перенести вікно на монітор",
            ["TipMoveWindow"] = "Перемістити активне вікно на наступний монітор",
            ["Qual90"] = "90% Ультра",
            ["Qual75"] = "75% Баланс",
            ["Qual55"] = "55% Швидко",
            ["Qual35"] = "35% Економія трафіку",
            ["AudioToggle"] = "Звук",
            ["StateOn"] = "Увімкнено",
            ["StateOff"] = "Вимкнено",
            ["Fullscreen"] = "На весь екран",
            ["CtrlAltDel"] = "Диспетчер завдань",
            ["LockRemote"] = "Заблокувати ПК",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "Знімок",
            ["Chat"] = "Чат сесії",
            ["ViewerIdle"] = "Очікування",
            ["NoActiveSession"] = "Немає активної сесії. Підключіться з панелі або адресної книги.",
            ["DropFilesHint"] = "Перетягніть файли сюди для миттєвого надсилання",
            ["LocalFiles"] = "ЛОКАЛЬНИЙ КОМП'ЮТЕР",
            ["RemoteFiles"] = "ВІДДАЛЕНИЙ КОМП'ЮТЕР",
            ["UpFolder"] = "Вгору",
            ["Refresh"] = "Оновити",
            ["Upload"] = "Надіслати",
            ["Download"] = "Завантажити",
            ["NewFolder"] = "Нова папка",
            ["Delete"] = "Видалити",
            ["FileReady"] = "Готово до передачі файлів (Drag & Drop)",
            ["FileUploading"] = "Надсилання",
            ["FileDownloading"] = "Завантаження",
            ["FileError"] = "Помилка",
            ["ColName"] = "ІМ'Я",
            ["ColSize"] = "РОЗМІР",
            ["ColModified"] = "ЗМІНЕНО",
            ["ColType"] = "ТИП",
            ["ColAlias"] = "ПРИСТРІЙ",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "Хост / IP-адреса",
            ["ColGroup"] = "ГРУПА",
            ["ColMac"] = "MAC-адреса (WOL)",
            ["ColAuth"] = "ДОСТУП",
            ["ColActions"] = "ДІЇ",
            ["AuthSavedPwd"] = "Збережений пароль",
            ["AuthPinOnly"] = "PIN / Підтвердження",
            ["DefaultGroup"] = "Робочі станції",
            ["DefaultDeviceName"] = "Віддалений ПК",
            ["AddDevice"] = "Додати пристрій",
            ["WakeOnLan"] = "Розбудити",
            ["DeleteBtn"] = "Видалити",
            ["HintAlias"] = "Назва пристрою",
            ["HintStormId"] = "STORM ID (9 цифр)",
            ["HintHost"] = "Host / IP / Код SC1",
            ["HintMac"] = "MAC-адреса (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "Група",
            ["AddDevicePwdLabel"] = "Постійний пароль (необов'язково, автовхід без PIN)",
            ["RelayServerUrl"] = "URL Relay STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "Прямий порт LAN / TCP",
            ["EnableRelay"] = "Увімкнути хмарний Relay",
            ["SaveNetworkBtn"] = "Зберегти мережеві налаштування",
            ["EmbeddedRelay"] = "Запустити вбудований Relay Hub на цьому ПК",
            ["StartHub"] = "Запустити локальний Hub",
            ["StopHub"] = "Зупинити локальний Hub",
            ["HubStopped"] = "Зупинено",
            ["HubListening"] = "Слухає на",
            ["DeployNote"] = "Використовуйте папку deploy/ (Docker / systemd / Nginx) для власного сервера relay.",
            ["UnattendedPwd"] = "Пароль постійного доступу",
            ["SavePassword"] = "Зберегти пароль",
            ["ClearPassword"] = "Очистити",
            ["PermControl"] = "Дозволити керування мишею і клавіатурою",
            ["PermClipboard"] = "Дозволити синхронізацію буфера обміну",
            ["PermFiles"] = "Дозволити передачу файлів",
            ["PermAudio"] = "Дозволити передачу звуку",
            ["PermSystem"] = "Дозволити системні дії",
            ["UiScale"] = "Масштаб інтерфейсу",
            ["AuditLogTitle"] = "ЖУРНАЛ АУДИТУ СЕСІЙ",
            ["ColTime"] = "ДАТА І ЧАС",
            ["ColPeer"] = "ПРИСТРІЙ",
            ["ColMode"] = "РЕЖИМ",
            ["ColEvent"] = "ПОДІЯ",
            ["AuditOutgoingConnected"] = "Встановлено вихідне з'єднання",
            ["AuditIncomingConnected"] = "Прийнято вхідне з'єднання",
            ["ModeLanDirect"] = "LAN Пряме",
            ["ModeDirectIp"] = "Прямий IP",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P Пряме",
            ["CheckUpdates"] = "Оновлення",
            ["About"] = "Про програму",
            ["TipLang"] = "Мова інтерфейсу",
            ["TipTheme"] = "Перемкнути тему оформлення",
            ["TipAccent"] = "Перемкнути колір акценту",
            ["TipFont"] = "Перемкнути шрифт інтерфейсу",
            ["TipUpdates"] = "Перевірити оновлення на STORM Portal та GitHub",
            ["TipAbout"] = "Про програму STORM CONNECT",
            ["ConsentTitle"] = "ЗАПИТ НА ВХІДНЕ ПІДКЛЮЧЕННЯ",
            ["ConsentPermControl"] = "Дозволити керування мишею і клавіатурою",
            ["ConsentPermClipboard"] = "Дозволити буфер обміну",
            ["ConsentPermFiles"] = "Дозволити передачу файлів",
            ["ConsentPermAudio"] = "Дозволити звук",
            ["AcceptFull"] = "Прийняти повний доступ",
            ["AcceptView"] = "Тільки перегляд",
            ["Decline"] = "Відхилити",
            ["AuthPromptTitle"] = "ВІДДАЛЕНА АВТЕНТИФІКАЦІЯ",
            ["AuthPromptMsg"] = "Введіть PIN або постійний пароль (порожньо для запиту підтвердження):",
            ["RememberConnectionChk"] = "Зберегти підключення і пароль",
            ["RememberAliasHint"] = "Назва підключення (Адресна книга)",
            ["Ok"] = "OK",
            ["Cancel"] = "Скасувати",
            ["Close"] = "Закрити",
            ["UpdateAvailableTitle"] = "ДОСТУПНЕ ОНОВЛЕННЯ",
            ["UpdateBtn"] = "Оновити",
            ["LaterBtn"] = "Пізніше",
            ["UpToDateMsg"] = "Встановлено найновішу версію",
            ["UpdateNewAvailable"] = "Доступний новий випуск.",
            ["AboutDesc"] = "Швидкісний віддалений робочий стіл, багатомоніторна трансляція, файловий менеджер, звук, буфер обміну, Wake-on-LAN та зашифрований relay екосистеми STORM.",
            ["TrayRestore"] = "Відкрити STORM CONNECT",
            ["TrayAbout"] = "Про програму",
            ["TrayExit"] = "Вихід",
            ["AutoOsLang"] = "Системна (Авто)",
            ["NavGuide"] = "Інструкція",
            ["TipToggleSidebar"] = "Згорнути або розгорнути панель",
            ["SasFingerprintLabel"] = "Код безпеки (SAS)",
            ["SubTabAppearance"] = "Оформлення",
            ["SubTabSecurity"] = "Безпека",
            ["SubTabAbout"] = "Про програму",
            ["AboutKpiVersion"] = "Версія",
            ["AboutKpiPlatform"] = "Платформа",
            ["AboutKpiProtocol"] = "Протокол",
            ["AboutKpiMode"] = "Режим",
            ["AboutKpiEngine"] = "Рушій",
            ["AboutKpiAccess"] = "Доступ",
            ["AboutModeInstalled"] = "Встановлено",
            ["AboutModePortable"] = "Портативна",
            ["AboutAccessAdmin"] = "Адміністратор",
            ["AboutAccessUser"] = "Звичайний",
            ["AboutAckTitle"] = "Подяки та екосистема",
            ["AboutAckBody"] = "Створено на .NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay і дизайн-системі STORM HYPER VELVET.",
            ["GuideTitle"] = "КОРОТКА ІНСТРУКЦІЯ",
            ["GuideQuickTitle"] = "1. Швидке підключення",
            ["GuideQuickBody"] = "Введіть 9-значний STORM ID, IP:Port, [IPv6]:Port або код SC1-... Пристрої LAN з'являються автоматично.",
            ["GuideAuthTitle"] = "2. Безпека і код SAS",
            ["GuideAuthBody"] = "Кожна сесія захищена ECDH P-256 + HKDF-SHA256 + AES-256-GCM. Звірте код SAS на обох екранах.",
            ["GuideFilesTitle"] = "3. Файловий менеджер",
            ["GuideFilesBody"] = "Використовуйте двопанельний менеджер або перетягуйте файли просто на екран (SHA-256).",
            ["GuideRelayTitle"] = "4. Вбудований хаб і власний Relay",
            ["GuideRelayBody"] = "Запустіть локальний хаб одним кліком або розгорніть deploy/ через Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. Клієнт Android",
            ["GuideAndroidBody"] = "Мобільне керування з масштабуванням, перемиканням моніторів, завантаженнями та автооновленням.",
            ["FooterReady"] = "Готовий",
            ["AppearanceNote"] = "Використовуйте верхню панель для перемикання мови (16 + Авто), теми (9), акценту (13) і шрифту (11).",
            ["SubTabSystem"] = "Система",
            ["SubTabBackup"] = "Резервна копія",
            ["AppearancePreviewTitle"] = "ЖИВИЙ ПОПЕРЕДНІЙ ПЕРЕГЛЯД",
            ["AppearancePreviewHint"] = "Тонка 1px огранка полів, жирні підписи, гармонійні кнопки та кольорові іконки.",
            ["PreviewPrimaryBtn"] = "Основна дія",
            ["PreviewEmeraldBtn"] = "Підтвердити",
            ["PreviewAmberBtn"] = "Увага",
            ["PreviewDangerBtn"] = "Відключити",
            ["ScaleAuto"] = "Автоматично (100%)",
            ["ReducedMotionLabel"] = "Зменшення руху (вимкнути анімації)",
            ["SystemGeneralTitle"] = "ЗАГАЛЬНЕ STORM",
            ["SystemAppTitle"] = "УНІКАЛЬНЕ STORM CONNECT",
            ["CloseToTrayLabel"] = "Згортати в системний трей при закритті вікна [X]",
            ["StartMinimizedLabel"] = "Запускати згорнутим у системний трей",
            ["SyncEcoProfileLabel"] = "Синхронізувати тему, акцент, шрифт, мову та масштаб з екосистемою STORM",
            ["AutoUpdateIntervalLabel"] = "Інтервал перевірки оновлень (годин)",
            ["OpenDataFolderBtn"] = "Відкрити теку даних",
            ["BackupOverviewTitle"] = "РЕЗЕРВНА КОПІЯ ТА ВІДНОВЛЕННЯ",
            ["BackupOverviewDesc"] = "Експорт та імпорт налаштувань STORM CONNECT у JSON. Локальні паролі та ключі автоматично виключаються.",
            ["BackupLayersTitle"] = "СКЛАД ДАНИХ",
            ["BackupIncludeBook"] = "Адресна книга (без збережених паролів)",
            ["BackupIncludeAudit"] = "Журнал аудиту сесій",
            ["BackupExportBtn"] = "Експорт у JSON",
            ["BackupImportBtn"] = "Імпорт із JSON",
            ["BackupSyncEcoNowBtn"] = "Синхронізація профілю STORM",
            ["BackupExportedOk"] = "Резервну копію успішно збережено.",
            ["BackupImportedOk"] = "Резервну копію імпортовано та застосовано.",
            ["BackupImportFailed"] = "Не вдалося імпортувати файл резервної копії.",
            ["EcoProfileSyncedOk"] = "Профіль синхронізовано з екосистемою STORM.",
            ["GuideSearchPlaceholder"] = "Пошук по інструкції...",
            ["GuideNoMatches"] = "За вашим запитом розділів не знайдено.",
            ["DeleteLabel"] = "Видалити",
            ["SendLabel"] = "Надіслати",
            ["FooterCenterReady"] = "Канал E2EE готовий",
        };

        var l_ur = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "تیز رفتار ملٹی مانیٹر ریموٹ ڈیسک ٹاپ، فائل ٹرانسفر اور سرور لیس ریلے",
            ["NavDashboard"] = "کنیکٹ",
            ["NavViewer"] = "ریموٹ سیشن",
            ["NavFiles"] = "فائل مینیجر",
            ["NavAddressBook"] = "ایڈریس بک",
            ["NavNetwork"] = "نیٹ ورک اور ریلے",
            ["NavSettings"] = "ترتیبات اور سیکیورٹی",
            ["MyStormId"] = "آپ کا STORM ID",
            ["CopyId"] = "ID کاپی کریں",
            ["CopyInvite"] = "دعوتی کوڈ کاپی کریں",
            ["Copied"] = "کاپی ہو گیا!",
            ["OneTimePin"] = "ون ٹائم PIN",
            ["RefreshPin"] = "PIN تازہ کریں",
            ["IncomingStatus"] = "آنے والی رسائی",
            ["EnableUnattendedLogin"] = "پاس ورڈ لاگ ان فعال کریں",
            ["UnattendedSetBadge"] = "مستقل پاس ورڈ ترتیب دیا گیا",
            ["UnattendedNotSetBadge"] = "پاس ورڈ سیٹ نہیں ہے",
            ["RelayOnline"] = "Mesh / Relay آن لائن",
            ["RelayOffline"] = "LAN / IPv6 براہ راست تیار",
            ["ActiveIncoming"] = "فعال مہمان",
            ["QuickConnectTitle"] = "ریموٹ ڈیوائس سے جڑیں",
            ["TargetPlaceholder"] = "STORM ID، IP:Port، [IPv6]:Port یا SC1-... دعوتی کوڈ درج کریں",
            ["ConnectBtn"] = "کنیکٹ کریں",
            ["DisconnectBtn"] = "منقطع کریں",
            ["ConnMethodLabel"] = "کنکشن کا طریقہ",
            ["MethodAuto"] = "خودکار (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "براہ راست LAN / VPN / IP",
            ["MethodInvite"] = "براہ راست دعوتی کوڈ (SC1-...)",
            ["MethodRelay"] = "کلاؤڈ / لوکل ریلے (WSS)",
            ["StatusReady"] = "تیار ہے۔ 9 ہندسوں کا STORM ID، IP یا SC1-... کوڈ درج کریں۔",
            ["StatusConnectingDirect"] = "براہ راست جڑ رہا ہے (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "LAN کے ذریعے جڑ رہا ہے...",
            ["StatusConnectingInvite"] = "دعوتی کوڈ کے ذریعے جڑ رہا ہے...",
            ["StatusConnectingRelay"] = "STORM CONNECT Relay کے ذریعے جڑ رہا ہے...",
            ["StatusWaitingConsent"] = "ریموٹ صارف کی منظوری کا انتظار...",
            ["StatusDeclinedByHost"] = "ریموٹ صارف نے کنکشن مسترد کر دیا۔",
            ["StatusConnectedSimple"] = "جڑ گیا",
            ["StatusIncomingDisabled"] = "ریموٹ ہوسٹ پر آنے والے کنکشن بند ہیں۔",
            ["StatusMissingChallenge"] = "ہوسٹ سے تصدیقی چیلنج نہیں ملا۔",
            ["StatusInvalidChallenge"] = "غلط تصدیقی چیلنج۔",
            ["StatusClosedBeforeAuth"] = "تصدیق سے پہلے کنکشن بند ہو گیا۔",
            ["StatusInvalidAuthResp"] = "غلط تصدیقی جواب۔",
            ["StatusWrongPinOrPwd"] = "غلط PIN یا پاس ورڈ۔ دوبارہ کوشش کریں یا منظوری کا انتظار کریں۔",
            ["StatusWaitingVideo"] = "جڑ گیا۔ ریموٹ اسکرین لوڈ ہو رہی ہے...",
            ["StatusRelayTimeout"] = "ریلے پیئرنگ کا وقت ختم ہو گیا۔",
            ["StatusSessionClosed"] = "سیشن بند ہو گیا",
            ["StatusConnectedTo"] = "{0} سے جڑ گیا",
            ["StatusConnected"] = "جڑ گیا",
            ["StatusDisconnected"] = "منقطع",
            ["StatusConnFailed"] = "کنکشن ناکام",
            ["StatusPeerNoResponse"] = "ریموٹ ڈیوائس نے جواب نہیں دیا۔",
            ["StatusConnectFirst"] = "فائلیں بھیجنے کے لیے پہلے کنیکٹ کریں۔",
            ["StatusWolSent"] = "Wake-on-LAN پیکٹ بھیجا گیا",
            ["StatusPwdSaved"] = "مستقل پاس ورڈ محفوظ ہو گیا (DPAPI + PBKDF2)۔",
            ["StatusPwdCleared"] = "مستقل پاس ورڈ صاف کر دیا گیا۔",
            ["StatusSavedShot"] = "اسکرین شاٹ محفوظ ہو گیا",
            ["ServerlessCardTitle"] = "بغیر سرور براہ راست رسائی",
            ["RefreshNetMap"] = "NAT / UPnP تازہ کریں",
            ["NotAvailable"] = "دستیاب نہیں",
            ["LanDevicesTitle"] = "مقامی نیٹ ورک (LAN) پر دستیاب",
            ["NoLanDevices"] = "مقامی نیٹ ورک پر STORM CONNECT آلات تلاش کیے جا رہے ہیں...",
            ["LiveTelemetry"] = "لائیو کارکردگی ٹیلی میٹری",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "ڈیلٹا",
            ["LabelRtt"] = "RTT",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "مانیٹر: کوئی سیشن نہیں",
            ["MonitorDisplay"] = "مانیٹر {0} ({1}x{2})",
            ["SelectMonitor"] = "مانیٹر",
            ["AllMonitors"] = "تمام مانیٹر ({0}x{1})",
            ["AllMonitorsShort"] = "تمام مانیٹر",
            ["BtnMoveWindow"] = "ونڈو مانیٹر پر منتقل کریں",
            ["TipMoveWindow"] = "فعال ونڈو کو اگلے مانیٹر پر منتقل کریں",
            ["Qual90"] = "90% الٹرا",
            ["Qual75"] = "75% متوازن",
            ["Qual55"] = "55% تیز",
            ["Qual35"] = "35% کم بینڈوتھ",
            ["AudioToggle"] = "آڈیو",
            ["StateOn"] = "فعال",
            ["StateOff"] = "غیر فعال",
            ["Fullscreen"] = "فل اسکرین",
            ["CtrlAltDel"] = "ٹاسک مینیجر",
            ["LockRemote"] = "PC لاک",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "اسکرین شاٹ",
            ["Chat"] = "سیشن چیٹ",
            ["ViewerIdle"] = "منتظر",
            ["NoActiveSession"] = "کوئی فعال ریموٹ سیشن نہیں ہے۔",
            ["DropFilesHint"] = "فوری اپلوڈ کے لیے فائلیں یہاں چھوڑیں",
            ["LocalFiles"] = "مقامی کمپیوٹر",
            ["RemoteFiles"] = "ریموٹ کمپیوٹر",
            ["UpFolder"] = "اوپر",
            ["Refresh"] = "تازہ کریں",
            ["Upload"] = "اپ لوڈ",
            ["Download"] = "ڈاؤن لوڈ",
            ["NewFolder"] = "نیا فولڈر",
            ["Delete"] = "حذف کریں",
            ["FileReady"] = "فائل ٹرانسفر کے لیے تیار",
            ["FileUploading"] = "اپلوڈ ہو رہا ہے",
            ["FileDownloading"] = "ڈاؤنلوڈ ہو رہا ہے",
            ["FileError"] = "خرابی",
            ["ColName"] = "نام",
            ["ColSize"] = "سائز",
            ["ColModified"] = "تبدیل شدہ",
            ["ColType"] = "قسم",
            ["ColAlias"] = "ڈیوائس کا نام",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "میزبان / آئی پی پتہ",
            ["ColGroup"] = "گروپ",
            ["ColMac"] = "میک پتہ (WOL)",
            ["ColAuth"] = "رسائی",
            ["ColActions"] = "اعمال",
            ["AuthSavedPwd"] = "محفوظ پاس ورڈ",
            ["AuthPinOnly"] = "PIN / منظوری",
            ["DefaultGroup"] = "ورک اسٹیشنز",
            ["DefaultDeviceName"] = "ریموٹ PC",
            ["AddDevice"] = "ڈیوائس شامل کریں",
            ["WakeOnLan"] = "جگائیں",
            ["DeleteBtn"] = "حذف کریں",
            ["HintAlias"] = "ڈیوائس کا نام",
            ["HintStormId"] = "STORM ID (9 ہندسے)",
            ["HintHost"] = "Host / IP / SC1 کوڈ",
            ["HintMac"] = "MAC پتہ",
            ["HintGroup"] = "گروپ",
            ["AddDevicePwdLabel"] = "مستقل پاس ورڈ (اختیاری)",
            ["RelayServerUrl"] = "STORM CONNECT Relay URL (WSS)",
            ["DirectTcpPort"] = "براہ راست LAN / TCP پورٹ",
            ["EnableRelay"] = "کلاؤڈ ریلے فعال کریں",
            ["SaveNetworkBtn"] = "نیٹ ورک ترتیبات محفوظ کریں",
            ["EmbeddedRelay"] = "اس PC پر مقامی ریلے ہب چلائیں",
            ["StartHub"] = "ہب شروع کریں",
            ["StopHub"] = "ہب بند کریں",
            ["HubStopped"] = "بند ہے",
            ["HubListening"] = "سن رہا ہے",
            ["DeployNote"] = "اپنے نجی ریلے سرور کے لیے deploy/ فولڈر استعمال کریں۔",
            ["UnattendedPwd"] = "مستقل رسائی کا پاس ورڈ",
            ["SavePassword"] = "پاس ورڈ محفوظ کریں",
            ["ClearPassword"] = "صاف کریں",
            ["PermControl"] = "ماؤس اور کی بورڈ کنٹرول کی اجازت دیں",
            ["PermClipboard"] = "کلپ بورڈ مطابقت پذیری کی اجازت دیں",
            ["PermFiles"] = "فائل ٹرانسفر کی اجازت دیں",
            ["PermAudio"] = "آڈیو کی اجازت دیں",
            ["PermSystem"] = "سسٹم اعمال کی اجازت دیں",
            ["UiScale"] = "انٹرفیس اسکیل",
            ["AuditLogTitle"] = "سیشن آڈٹ لاگ",
            ["ColTime"] = "تاریخ اور وقت",
            ["ColPeer"] = "پیئر",
            ["ColMode"] = "موڈ",
            ["ColEvent"] = "واقعہ",
            ["AuditOutgoingConnected"] = "باہر جانے والا کنکشن قائم ہوا",
            ["AuditIncomingConnected"] = "آنے والا کنکشن قبول ہوا",
            ["ModeLanDirect"] = "LAN براہ راست",
            ["ModeDirectIp"] = "براہ راست IP",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P براہ راست",
            ["CheckUpdates"] = "اپ ڈیٹس",
            ["About"] = "تعارف",
            ["TipLang"] = "انٹرفیس کی زبان",
            ["TipTheme"] = "تھیم تبدیل کریں",
            ["TipAccent"] = "ایکسنٹ رنگ تبدیل کریں",
            ["TipFont"] = "فونٹ تبدیل کریں",
            ["TipUpdates"] = "اپ ڈیٹس چیک کریں",
            ["TipAbout"] = "STORM CONNECT کے بارے میں",
            ["ConsentTitle"] = "آنے والے کنکشن کی درخواست",
            ["ConsentPermControl"] = "ماؤس اور کی بورڈ کی اجازت",
            ["ConsentPermClipboard"] = "کلپ بورڈ کی اجازت",
            ["ConsentPermFiles"] = "فائل ٹرانسفر کی اجازت",
            ["ConsentPermAudio"] = "آڈیو کی اجازت",
            ["AcceptFull"] = "مکمل کنٹرول قبول کریں",
            ["AcceptView"] = "صرف دیکھیں",
            ["Decline"] = "مسترد کریں",
            ["AuthPromptTitle"] = "ریموٹ تصدیق",
            ["AuthPromptMsg"] = "PIN یا مستقل پاس ورڈ درج کریں (منظوری کے لیے خالی چھوڑ دیں):",
            ["RememberConnectionChk"] = "کنکشن اور پاس ورڈ محفوظ کریں",
            ["RememberAliasHint"] = "کنکشن کا نام",
            ["Ok"] = "OK",
            ["Cancel"] = "منسوخ",
            ["Close"] = "بند کریں",
            ["UpdateAvailableTitle"] = "اپ ڈیٹ دستیاب ہے",
            ["UpdateBtn"] = "اپ ڈیٹ",
            ["LaterBtn"] = "بعد میں",
            ["UpToDateMsg"] = "تازہ ترین ورژن انسٹال ہے",
            ["UpdateNewAvailable"] = "نیا ریلیز دستیاب ہے۔",
            ["AboutDesc"] = "STORM ایکو سسٹم کے لیے تیز رفتار ملٹی مانیٹر ریموٹ ڈیسک ٹاپ، فائل مینیجر، آڈیو، کلپ بورڈ، Wake-on-LAN اور خفیہ ریلے۔",
            ["TrayRestore"] = "STORM CONNECT کھولیں",
            ["TrayAbout"] = "تعارف",
            ["TrayExit"] = "باہر نکلیں",
            ["AutoOsLang"] = "سسٹم (خودکار)",
            ["NavGuide"] = "ہدایات",
            ["TipToggleSidebar"] = "سائیڈ بار ٹوگل کریں",
            ["SasFingerprintLabel"] = "سیکیورٹی کوڈ (SAS)",
            ["SubTabAppearance"] = "ظاہری شکل",
            ["SubTabSecurity"] = "سیکیورٹی",
            ["SubTabAbout"] = "تعارف",
            ["AboutKpiVersion"] = "ورژن",
            ["AboutKpiPlatform"] = "پلیٹ فارم",
            ["AboutKpiProtocol"] = "پروٹوکول",
            ["AboutKpiMode"] = "موڈ",
            ["AboutKpiEngine"] = "انجن",
            ["AboutKpiAccess"] = "رسائی",
            ["AboutModeInstalled"] = "انسٹال شدہ",
            ["AboutModePortable"] = "پورٹ ایبل",
            ["AboutAccessAdmin"] = "ایڈمنسٹریٹر",
            ["AboutAccessUser"] = "صارف",
            ["AboutAckTitle"] = "شکریہ اور ایکو سسٹم",
            ["AboutAckBody"] = ".NET 10، WPF، DXGI، ECDH P-256، AES-256-GCM، WSS Relay اور STORM HYPER VELVET پر بنایا گیا۔",
            ["GuideTitle"] = "فوری رہنمائی",
            ["GuideQuickTitle"] = "1. تیز کنکشن",
            ["GuideQuickBody"] = "9 ہندسوں کا STORM ID، IP:Port یا SC1-... کوڈ درج کریں۔ LAN آلات خودکار دکھائی دیتے ہیں۔",
            ["GuideAuthTitle"] = "2. سیکیورٹی اور SAS کوڈ",
            ["GuideAuthBody"] = "ہر سیشن ECDH P-256 + HKDF-SHA256 + AES-256-GCM سے محفوظ ہے۔ دونوں اسکرینوں پر SAS کوڈ ملائیں۔",
            ["GuideFilesTitle"] = "3. فائل مینیجر",
            ["GuideFilesBody"] = "دو پینل مینیجر استعمال کریں یا فائلیں براہ راست ریموٹ اسکرین پر چھوڑیں (SHA-256)۔",
            ["GuideRelayTitle"] = "4. مقامی ہب اور نجی ریلے",
            ["GuideRelayBody"] = "ایک کلک سے مقامی ہب شروع کریں یا deploy/ فولڈر سے اپنا TLS ریلے چلائیں۔",
            ["GuideAndroidTitle"] = "5. اینڈرائیڈ کلائنٹ",
            ["GuideAndroidBody"] = "زوم، مانیٹر سوئچنگ، ڈاؤنلوڈ اور آٹو اپ ڈیٹ کے ساتھ موبائل کنٹرول۔",
            ["FooterReady"] = "تیار",
            ["AppearanceNote"] = "زبان (16 + خودکار)، تھیم (9)، ایکسنٹ (13) اور فونٹ (11) تبدیل کرنے کے لیے اوپر کے سلیکٹرز استعمال کریں۔",
            ["SubTabSystem"] = "سسٹم",
            ["SubTabBackup"] = "بیک اپ",
            ["AppearancePreviewTitle"] = "لائیو ظاہری پیش نظارہ",
            ["AppearancePreviewHint"] = "باریک 1px کنارے، جلی لیبل، ہم آہنگ بٹن اور رنگین آئیکنز۔",
            ["PreviewPrimaryBtn"] = "بنیادی عمل",
            ["PreviewEmeraldBtn"] = "تصدیق کریں",
            ["PreviewAmberBtn"] = "توجہ",
            ["PreviewDangerBtn"] = "منقطع کریں",
            ["ScaleAuto"] = "خودکار (100%)",
            ["ReducedMotionLabel"] = "کم حرکت (اینیمیشنز بند کریں)",
            ["SystemGeneralTitle"] = "عمومی STORM نظام",
            ["SystemAppTitle"] = "STORM CONNECT سیکیورٹی اور رسائی",
            ["CloseToTrayLabel"] = "ونڈو بند کرنے [X] پر سسٹم ٹرے میں رکھیں",
            ["StartMinimizedLabel"] = "سسٹم ٹرے میں چھوٹا شروع کریں",
            ["SyncEcoProfileLabel"] = "STORM پروفائل کے ساتھ تھیم، رنگ، فونٹ اور زبان ہم آہنگ کریں",
            ["AutoUpdateIntervalLabel"] = "اپ ڈیٹ چیک کا وقفہ (گھنٹے)",
            ["OpenDataFolderBtn"] = "ڈیٹا فولڈر کھولیں",
            ["BackupOverviewTitle"] = "ترتیبات کا بیک اپ اور بحالی",
            ["BackupOverviewDesc"] = "STORM CONNECT کی ترتیبات JSON میں محفوظ یا بحال کریں۔ محفوظ پاس ورڈز حفاظت کے لیے خارج کیے جاتے ہیں۔",
            ["BackupLayersTitle"] = "شامل ڈیٹا",
            ["BackupIncludeBook"] = "ایڈریس بک (محفوظ پاس ورڈز کے بغیر)",
            ["BackupIncludeAudit"] = "سیشن آڈٹ لاگ",
            ["BackupExportBtn"] = "بیک اپ JSON برآمد کریں",
            ["BackupImportBtn"] = "بیک اپ JSON درآمد کریں",
            ["BackupSyncEcoNowBtn"] = "STORM پروفائل ہم آہنگ کریں",
            ["BackupExportedOk"] = "بیک اپ کامیابی سے محفوظ ہو گیا۔",
            ["BackupImportedOk"] = "بیک اپ درآمد اور لاگو ہو گیا۔",
            ["BackupImportFailed"] = "بیک اپ فائل درآمد کرنے میں ناکامی۔",
            ["EcoProfileSyncedOk"] = "STORM پروفائل کے ساتھ ہم آہنگ ہو گیا۔",
            ["GuideSearchPlaceholder"] = "ہدایات میں تلاش کریں...",
            ["GuideNoMatches"] = "تلاش کے مطابق کوئی حصہ نہیں ملا۔",
            ["DeleteLabel"] = "حذف کریں",
            ["SendLabel"] = "بھیجیں",
            ["FooterCenterReady"] = "خفیہ چینل تیار",
        };

        var l_ar = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "سطح مكتب بعيد متعدد الشاشات عالي السرعة ونقل ملفات ومرحّل دون خادم",
            ["NavDashboard"] = "اتصال",
            ["NavViewer"] = "جلسة بعيدة",
            ["NavFiles"] = "مدير الملفات",
            ["NavAddressBook"] = "دفتر العناوين",
            ["NavNetwork"] = "الشبكة والمرحّل",
            ["NavSettings"] = "الإعدادات والأمان",
            ["MyStormId"] = "معرّف STORM الخاص بك",
            ["CopyId"] = "نسخ المعرّف",
            ["CopyInvite"] = "نسخ رمز الدعوة",
            ["Copied"] = "تم النسخ!",
            ["OneTimePin"] = "رمز PIN لمرة واحدة",
            ["RefreshPin"] = "تحديث PIN",
            ["IncomingStatus"] = "الوصول الوارد",
            ["EnableUnattendedLogin"] = "تفعيل الدخول بكلمة المرور",
            ["UnattendedSetBadge"] = "تم ضبط كلمة مرور دائمة",
            ["UnattendedNotSetBadge"] = "لم يتم تعيين كلمة مرور",
            ["RelayOnline"] = "Mesh / Relay متصل",
            ["RelayOffline"] = "LAN / IPv6 المباشر جاهز",
            ["ActiveIncoming"] = "الضيوف النشطون",
            ["QuickConnectTitle"] = "الاتصال بجهاز بعيد",
            ["TargetPlaceholder"] = "أدخل STORM ID أو IP:Port أو [IPv6]:Port أو رمز SC1-...",
            ["ConnectBtn"] = "اتصال",
            ["DisconnectBtn"] = "قطع الاتصال",
            ["ConnMethodLabel"] = "طريقة الاتصال",
            ["MethodAuto"] = "تلقائي (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "مباشر LAN / VPN / IP",
            ["MethodInvite"] = "رمز دعوة مباشر (SC1-...)",
            ["MethodRelay"] = "مرحّل سحابي / محلي (WSS)",
            ["StatusReady"] = "جاهز. أدخل STORM ID من 9 أرقام أو IP:Port أو رمز SC1-...",
            ["StatusConnectingDirect"] = "جار الاتصال المباشر (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "جار الاتصال عبر LAN المباشر...",
            ["StatusConnectingInvite"] = "جار الاتصال عبر رمز الدعوة...",
            ["StatusConnectingRelay"] = "جار الاتصال عبر STORM CONNECT Relay...",
            ["StatusWaitingConsent"] = "بانتظار موافقة المستخدم البعيد...",
            ["StatusDeclinedByHost"] = "تم رفض الاتصال من المستخدم البعيد.",
            ["StatusConnectedSimple"] = "متصل",
            ["StatusIncomingDisabled"] = "الاتصالات الواردة معطلة على الجهاز البعيد.",
            ["StatusMissingChallenge"] = "تحدي المصادقة مفقود من المضيف.",
            ["StatusInvalidChallenge"] = "تحدي مصادقة غير صالح.",
            ["StatusClosedBeforeAuth"] = "أغلق الاتصال قبل المصادقة.",
            ["StatusInvalidAuthResp"] = "استجابة مصادقة غير صالحة.",
            ["StatusWrongPinOrPwd"] = "PIN أو كلمة مرور خاطئة. حاول مجددا أو انتظر الموافقة.",
            ["StatusWaitingVideo"] = "متصل. جار تحميل صورة الشاشة البعيدة...",
            ["StatusRelayTimeout"] = "انتهت مهلة الاقتران عبر المرحّل.",
            ["StatusSessionClosed"] = "تم إغلاق الجلسة",
            ["StatusConnectedTo"] = "متصل بـ {0}",
            ["StatusConnected"] = "متصل",
            ["StatusDisconnected"] = "غير متصل",
            ["StatusConnFailed"] = "فشل الاتصال",
            ["StatusPeerNoResponse"] = "الجهاز البعيد لا يستجيب (غير متصل).",
            ["StatusConnectFirst"] = "اتصل بالجهاز البعيد أولا لنقل الملفات.",
            ["StatusWolSent"] = "تم إرسال حزمة Wake-on-LAN",
            ["StatusPwdSaved"] = "تم حفظ كلمة المرور الدائمة (DPAPI + PBKDF2).",
            ["StatusPwdCleared"] = "تم مسح كلمة المرور الدائمة.",
            ["StatusSavedShot"] = "تم حفظ لقطة الشاشة",
            ["ServerlessCardTitle"] = "وصول مباشر بدون خادم",
            ["RefreshNetMap"] = "تحديث NAT / UPnP",
            ["NotAvailable"] = "غير متاح",
            ["LanDevicesTitle"] = "الأجهزة المكتشفة في الشبكة المحلية (LAN)",
            ["NoLanDevices"] = "جار فحص الشبكة المحلية عن أجهزة STORM CONNECT...",
            ["LiveTelemetry"] = "قياسات الأداء المباشرة",
            ["UnitMs"] = "مللي ث",
            ["UnitMbps"] = "ميجابت/ث",
            ["LabelDelta"] = "دلتا",
            ["LabelRtt"] = "RTT",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "الشاشة: لا توجد جلسة",
            ["MonitorDisplay"] = "الشاشة {0} ({1}x{2})",
            ["SelectMonitor"] = "الشاشة",
            ["AllMonitors"] = "كل الشاشات ({0}x{1})",
            ["AllMonitorsShort"] = "كل الشاشات",
            ["BtnMoveWindow"] = "نقل النافذة للشاشة",
            ["TipMoveWindow"] = "نقل النافذة النشطة إلى الشاشة التالية",
            ["Qual90"] = "90% فائق",
            ["Qual75"] = "75% متوازن",
            ["Qual55"] = "55% سريع",
            ["Qual35"] = "35% نطاق ترددي منخفض",
            ["AudioToggle"] = "الصوت",
            ["StateOn"] = "مفعل",
            ["StateOff"] = "معطل",
            ["Fullscreen"] = "ملء الشاشة",
            ["CtrlAltDel"] = "مدير المهام",
            ["LockRemote"] = "قفل الجهاز",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "لقطة شاشة",
            ["Chat"] = "دردشة الجلسة",
            ["ViewerIdle"] = "خامل",
            ["NoActiveSession"] = "لا توجد جلسة بعيدة نشطة.",
            ["DropFilesHint"] = "اسحب وأفلت الملفات هنا للرفع الفوري",
            ["LocalFiles"] = "الجهاز المحلي",
            ["RemoteFiles"] = "الجهاز البعيد",
            ["UpFolder"] = "لأعلى",
            ["Refresh"] = "تحديث",
            ["Upload"] = "رفع",
            ["Download"] = "تنزيل",
            ["NewFolder"] = "مجلد جديد",
            ["Delete"] = "حذف",
            ["FileReady"] = "جاهز لنقل الملفات",
            ["FileUploading"] = "جار الرفع",
            ["FileDownloading"] = "جار التنزيل",
            ["FileError"] = "خطأ",
            ["ColName"] = "الاسم",
            ["ColSize"] = "الحجم",
            ["ColModified"] = "التعديل",
            ["ColType"] = "النوع",
            ["ColAlias"] = "اسم الجهاز",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "المضيف / عنوان IP",
            ["ColGroup"] = "المجموعة",
            ["ColMac"] = "عنوان MAC (WOL)",
            ["ColAuth"] = "الوصول",
            ["ColActions"] = "إجراءات",
            ["AuthSavedPwd"] = "كلمة مرور محفوظة",
            ["AuthPinOnly"] = "PIN / موافقة",
            ["DefaultGroup"] = "محطات العمل",
            ["DefaultDeviceName"] = "حاسوب بعيد",
            ["AddDevice"] = "إضافة جهاز",
            ["WakeOnLan"] = "إيقاظ",
            ["DeleteBtn"] = "حذف",
            ["HintAlias"] = "اسم الجهاز",
            ["HintStormId"] = "STORM ID (9 أرقام)",
            ["HintHost"] = "Host / IP / رمز SC1",
            ["HintMac"] = "عنوان MAC",
            ["HintGroup"] = "المجموعة",
            ["AddDevicePwdLabel"] = "كلمة مرور دائمة (اختياري)",
            ["RelayServerUrl"] = "رابط المرحّل STORM CONNECT (WSS)",
            ["DirectTcpPort"] = "منفذ LAN / TCP المباشر",
            ["EnableRelay"] = "تفعيل المرحّل السحابي الاحتياطي",
            ["SaveNetworkBtn"] = "حفظ إعدادات الشبكة",
            ["EmbeddedRelay"] = "تشغيل مرحّل محلي على هذا الجهاز",
            ["StartHub"] = "تشغيل المحور المحلي",
            ["StopHub"] = "إيقاف المحور المحلي",
            ["HubStopped"] = "متوقف",
            ["HubListening"] = "يستمع على",
            ["DeployNote"] = "استخدم مجلد deploy/ لتشغيل مرحّل خاص على نطاقك.",
            ["UnattendedPwd"] = "كلمة مرور الوصول غير المراقب",
            ["SavePassword"] = "حفظ كلمة المرور",
            ["ClearPassword"] = "مسح",
            ["PermControl"] = "السماح بالتحكم بالماوس ولوحة المفاتيح",
            ["PermClipboard"] = "السماح بمزامنة الحافظة",
            ["PermFiles"] = "السماح بنقل الملفات",
            ["PermAudio"] = "السماح ببث الصوت",
            ["PermSystem"] = "السماح بإجراءات النظام",
            ["UiScale"] = "مقياس الواجهة",
            ["AuditLogTitle"] = "سجل تدقيق الجلسات",
            ["ColTime"] = "التاريخ والوقت",
            ["ColPeer"] = "النظير",
            ["ColMode"] = "الوضع",
            ["ColEvent"] = "الحدث",
            ["AuditOutgoingConnected"] = "تم إنشاء اتصال صادر",
            ["AuditIncomingConnected"] = "تم قبول اتصال وارد",
            ["ModeLanDirect"] = "LAN مباشر",
            ["ModeDirectIp"] = "IP مباشر",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P مباشر",
            ["CheckUpdates"] = "التحديثات",
            ["About"] = "حول البرنامج",
            ["TipLang"] = "لغة الواجهة",
            ["TipTheme"] = "تغيير المظهر",
            ["TipAccent"] = "تغيير اللون المميز",
            ["TipFont"] = "تغيير الخط",
            ["TipUpdates"] = "التحقق من التحديثات",
            ["TipAbout"] = "حول STORM CONNECT",
            ["ConsentTitle"] = "طلب اتصال وارد",
            ["ConsentPermControl"] = "السماح بالماوس ولوحة المفاتيح",
            ["ConsentPermClipboard"] = "السماح بالحافظة",
            ["ConsentPermFiles"] = "السماح بنقل الملفات",
            ["ConsentPermAudio"] = "السماح بالصوت",
            ["AcceptFull"] = "قبول تحكم كامل",
            ["AcceptView"] = "عرض فقط",
            ["Decline"] = "رفض",
            ["AuthPromptTitle"] = "مصادقة بعيدة",
            ["AuthPromptMsg"] = "أدخل PIN أو كلمة المرور الدائمة (اتركه فارغا لطلب الموافقة):",
            ["RememberConnectionChk"] = "حفظ الاتصال وكلمة المرور",
            ["RememberAliasHint"] = "اسم الاتصال",
            ["Ok"] = "موافق",
            ["Cancel"] = "إلغاء",
            ["Close"] = "إغلاق",
            ["UpdateAvailableTitle"] = "يتوفر تحديث",
            ["UpdateBtn"] = "تحديث",
            ["LaterBtn"] = "لاحقا",
            ["UpToDateMsg"] = "لديك أحدث إصدار مثبت",
            ["UpdateNewAvailable"] = "يتوفر إصدار جديد.",
            ["AboutDesc"] = "سطح مكتب بعيد عالي السرعة ومتعدد الشاشات مع نقل ملفات وصوت وحافظة وWake-on-LAN ومرحّل مشفر لمنظومة STORM.",
            ["TrayRestore"] = "فتح STORM CONNECT",
            ["TrayAbout"] = "حول",
            ["TrayExit"] = "خروج",
            ["AutoOsLang"] = "النظام (تلقائي)",
            ["NavGuide"] = "الدليل",
            ["TipToggleSidebar"] = "إظهار/إخفاء الشريط الجانبي",
            ["SasFingerprintLabel"] = "رمز الأمان (SAS)",
            ["SubTabAppearance"] = "المظهر",
            ["SubTabSecurity"] = "الأمان",
            ["SubTabAbout"] = "حول البرنامج",
            ["AboutKpiVersion"] = "الإصدار",
            ["AboutKpiPlatform"] = "المنصة",
            ["AboutKpiProtocol"] = "البروتوكول",
            ["AboutKpiMode"] = "الوضع",
            ["AboutKpiEngine"] = "المحرك",
            ["AboutKpiAccess"] = "الصلاحية",
            ["AboutModeInstalled"] = "مثبّت",
            ["AboutModePortable"] = "محمول",
            ["AboutAccessAdmin"] = "مسؤول النظام",
            ["AboutAccessUser"] = "مستخدم",
            ["AboutAckTitle"] = "الشكر والمنظومة",
            ["AboutAckBody"] = "مبني باستخدام .NET 10 وWPF وDXGI وECDH P-256 وAES-256-GCM وWSS Relay ونظام تصميم STORM HYPER VELVET.",
            ["GuideTitle"] = "دليل البدء السريع",
            ["GuideQuickTitle"] = "1. اتصال سريع",
            ["GuideQuickBody"] = "أدخل STORM ID من 9 أرقام أو IP:Port أو رمز SC1-... وتظهر أجهزة LAN تلقائيا.",
            ["GuideAuthTitle"] = "2. الأمان ورمز SAS",
            ["GuideAuthBody"] = "كل جلسة محمية بـ ECDH P-256 + HKDF-SHA256 + AES-256-GCM. قارن رمز SAS على الشاشتين.",
            ["GuideFilesTitle"] = "3. مدير الملفات",
            ["GuideFilesBody"] = "استخدم اللوحتين أو اسحب الملفات مباشرة إلى الشاشة البعيدة مع تحقق SHA-256.",
            ["GuideRelayTitle"] = "4. المحور المحلي والمرحّل الخاص",
            ["GuideRelayBody"] = "شغّل محورا محليا بنقرة واحدة أو انشر deploy/ عبر Docker / systemd / Nginx.",
            ["GuideAndroidTitle"] = "5. تطبيق Android",
            ["GuideAndroidBody"] = "تحكم عبر الهاتف مع التكبير وتبديل الشاشات والتنزيلات والتحديث التلقائي.",
            ["FooterReady"] = "جاهز",
            ["AppearanceNote"] = "استخدم قوائم الشريط العلوي لتبديل اللغة (16 + تلقائي) والمظهر (9) واللون (13) والخط (11) فورا.",
            ["SubTabSystem"] = "النظام",
            ["SubTabBackup"] = "النسخ الاحتياطي",
            ["AppearancePreviewTitle"] = "معاينة مباشرة للمظهر",
            ["AppearancePreviewHint"] = "حواف دقيقة 1px، تسميات عريضة، أزرار متناسقة وأيقونات ملونة.",
            ["PreviewPrimaryBtn"] = "إجراء رئيسي",
            ["PreviewEmeraldBtn"] = "تأكيد",
            ["PreviewAmberBtn"] = "تنبيه",
            ["PreviewDangerBtn"] = "قطع الاتصال",
            ["ScaleAuto"] = "تلقائي (100%)",
            ["ReducedMotionLabel"] = "تقليل الحركة (إيقاف الرسوم المتحركة)",
            ["SystemGeneralTitle"] = "عام لنظام STORM",
            ["SystemAppTitle"] = "أمان ووصول STORM CONNECT",
            ["CloseToTrayLabel"] = "التصغير إلى شريط النظام عند إغلاق النافذة [X]",
            ["StartMinimizedLabel"] = "البدء مصغرا في شريط النظام",
            ["SyncEcoProfileLabel"] = "مزامنة السمة واللون والخط واللغة والمقياس مع STORM",
            ["AutoUpdateIntervalLabel"] = "فترة فحص التحديثات التلقائية (ساعات)",
            ["OpenDataFolderBtn"] = "فتح مجلد البيانات",
            ["BackupOverviewTitle"] = "النسخ الاحتياطي واستعادة الإعدادات",
            ["BackupOverviewDesc"] = "تصدير أو استيراد إعدادات STORM CONNECT بصيغة JSON. يتم استبعاد كلمات المرور المرتبطة بالجهاز.",
            ["BackupLayersTitle"] = "طبقات البيانات المضمنة",
            ["BackupIncludeBook"] = "دفتر العناوين (دون كلمات المرور المحفوظة)",
            ["BackupIncludeAudit"] = "سجل تدقيق الجلسات",
            ["BackupExportBtn"] = "تصدير نسخة JSON",
            ["BackupImportBtn"] = "استيراد نسخة JSON",
            ["BackupSyncEcoNowBtn"] = "مزامنة ملف STORM",
            ["BackupExportedOk"] = "تم تصدير النسخة الاحتياطية بنجاح.",
            ["BackupImportedOk"] = "تم استيراد النسخة الاحتياطية وتطبيقها.",
            ["BackupImportFailed"] = "فشل استيراد ملف النسخة الاحتياطية.",
            ["EcoProfileSyncedOk"] = "تمت المزامنة مع ملف بيئة STORM.",
            ["GuideSearchPlaceholder"] = "البحث في الدليل...",
            ["GuideNoMatches"] = "لا توجد أقسام مطابقة لبحثك.",
            ["DeleteLabel"] = "حذف",
            ["SendLabel"] = "إرسال",
            ["FooterCenterReady"] = "قناة E2EE جاهزة",
        };

        var l_hi = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "तेज मल्टी-मॉनिटर रिमोट डेस्कटॉप, फाइल ट्रांसफर और बिना सर्वर डायरेक्ट कनेक्शन",
            ["NavDashboard"] = "कनेक्ट",
            ["NavViewer"] = "रिमोट स्क्रीन",
            ["NavFiles"] = "फाइल प्रबंधक",
            ["NavAddressBook"] = "एड्रेस बुक",
            ["NavNetwork"] = "नेटवर्क और रिले",
            ["NavSettings"] = "सेटिंग्स और सुरक्षा",
            ["MyStormId"] = "आपका STORM ID",
            ["CopyId"] = "ID कॉपी करें",
            ["CopyInvite"] = "इनवाइट कोड कॉपी करें",
            ["Copied"] = "कॉपी हुआ!",
            ["OneTimePin"] = "वन-टाइम PIN",
            ["RefreshPin"] = "PIN रीफ्रेश करें",
            ["IncomingStatus"] = "आने वाली कनेक्शन अनुमति",
            ["EnableUnattendedLogin"] = "स्थायी पासवर्ड लॉगिन सक्षम करें",
            ["UnattendedSetBadge"] = "स्थायी पासवर्ड सेट है",
            ["UnattendedNotSetBadge"] = "पासवर्ड सेट नहीं है",
            ["RelayOnline"] = "सर्वरलेस मेश / रिले ऑनलाइन",
            ["RelayOffline"] = "LAN / IPv6 डायरेक्ट तैयार",
            ["ActiveIncoming"] = "सक्रिय अतिथि",
            ["QuickConnectTitle"] = "रिमोट डिवाइस से कनेक्ट करें",
            ["TargetPlaceholder"] = "STORM ID, IP:पोर्ट, [IPv6]:पोर्ट या SC1-... कोड दर्ज करें",
            ["ConnectBtn"] = "कनेक्ट",
            ["DisconnectBtn"] = "डिस्कनेक्ट",
            ["ConnMethodLabel"] = "कनेक्शन विधि",
            ["MethodAuto"] = "ऑटो (LAN / IPv6 / UPnP / रिले)",
            ["MethodDirect"] = "डायरेक्ट LAN / VPN / IP (बिना सर्वर)",
            ["MethodInvite"] = "डायरेक्ट इनवाइट कोड (SC1-... बिना सर्वर)",
            ["MethodRelay"] = "क्लाउड / लोकल रिले (WSS)",
            ["StatusReady"] = "तैयार। 9 अंकों की STORM ID, IP:पोर्ट या SC1-... कोड दर्ज करें।",
            ["StatusConnectingDirect"] = "सीधे कनेक्ट हो रहा है (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "LAN के माध्यम से कनेक्ट हो रहा है...",
            ["StatusConnectingInvite"] = "इनवाइट कोड के माध्यम से कनेक्ट हो रहा है...",
            ["StatusConnectingRelay"] = "STORM CONNECT रिले के माध्यम से कनेक्ट हो रहा है...",
            ["StatusWaitingConsent"] = "रिमोट उपयोगकर्ता की स्वीकृति की प्रतीक्षा...",
            ["StatusDeclinedByHost"] = "रिमोट उपयोगकर्ता ने कनेक्शन अस्वीकार किया।",
            ["StatusConnectedSimple"] = "कनेक्टेड",
            ["StatusIncomingDisabled"] = "रिमोट पीसी पर आने वाले कनेक्शन बंद हैं।",
            ["StatusMissingChallenge"] = "होस्ट से प्रमाणीकरण चुनौती गायब है।",
            ["StatusInvalidChallenge"] = "अमान्य प्रमाणीकरण चुनौती।",
            ["StatusClosedBeforeAuth"] = "प्रमाणीकरण से पहले कनेक्शन बंद हो गया।",
            ["StatusInvalidAuthResp"] = "अमान्य प्रमाणीकरण उत्तर।",
            ["StatusWrongPinOrPwd"] = "गलत PIN या पासवर्ड। पुनः प्रयास करें या होस्ट की स्वीकृति की प्रतीक्षा करें।",
            ["StatusWaitingVideo"] = "कनेक्टेड। रिमोट स्क्रीन लोड हो रही है...",
            ["StatusRelayTimeout"] = "रिले पेयरिंग समय समाप्त।",
            ["StatusSessionClosed"] = "सत्र बंद हो गया",
            ["StatusConnectedTo"] = "{0} से कनेक्टेड",
            ["StatusConnected"] = "कनेक्टेड",
            ["StatusDisconnected"] = "डिस्कनेक्टेड",
            ["StatusConnFailed"] = "कनेक्शन विफल",
            ["StatusPeerNoResponse"] = "रिमोट डिवाइस उत्तर नहीं दे रहा है (ऑफलाइन)।",
            ["StatusConnectFirst"] = "फाइलें भेजने से पहले डिवाइस से कनेक्ट करें।",
            ["StatusWolSent"] = "Wake-on-LAN पैकेट भेजा गया",
            ["StatusPwdSaved"] = "स्थायी पासवर्ड सहेजा गया (DPAPI + PBKDF2)।",
            ["StatusPwdCleared"] = "स्थायी पासवर्ड हटाया गया।",
            ["StatusSavedShot"] = "स्क्रीनशॉट सहेजा गया",
            ["ServerlessCardTitle"] = "बिना सर्वर डायरेक्ट एक्सेस (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "NAT / UPnP रीफ्रेश करें",
            ["NotAvailable"] = "उपलब्ध नहीं",
            ["LanDevicesTitle"] = "लोकल नेटवर्क पर खोजे गए डिवाइस (LAN)",
            ["NoLanDevices"] = "लोकल नेटवर्क में STORM CONNECT डिवाइस खोजे जा रहे हैं...",
            ["LiveTelemetry"] = "लाइव प्रदर्शन टेलीमेट्री",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "डेल्टा",
            ["LabelRtt"] = "पिंग",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "मॉनिटर: कोई सक्रिय सत्र नहीं",
            ["MonitorDisplay"] = "मॉनिटर {0} ({1}x{2})",
            ["SelectMonitor"] = "मॉनिटर",
            ["AllMonitors"] = "सभी मॉनिटर ({0}x{1})",
            ["AllMonitorsShort"] = "सभी मॉनिटर",
            ["BtnMoveWindow"] = "विंडो मॉनिटर पर ले जाएं",
            ["TipMoveWindow"] = "सक्रिय विंडो को अगले मॉनिटर पर ले जाएं",
            ["Qual90"] = "90% अल्ट्रा",
            ["Qual75"] = "75% संतुलित",
            ["Qual55"] = "55% तेज",
            ["Qual35"] = "35% कम बैंडविड्थ",
            ["AudioToggle"] = "ऑडियो",
            ["StateOn"] = "चालू",
            ["StateOff"] = "बंद",
            ["Fullscreen"] = "फुलस्क्रीन",
            ["CtrlAltDel"] = "टास्क मैनेजर",
            ["LockRemote"] = "लॉक",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "स्क्रीनशॉट",
            ["Chat"] = "चैट",
            ["ViewerIdle"] = "प्रतीक्षा",
            ["NoActiveSession"] = "कोई सक्रिय सत्र नहीं। डैशबोर्ड या एड्रेस बुक से कनेक्ट करें।",
            ["DropFilesHint"] = "तुरंत अपलोड करने के लिए फाइलें यहां खींचें और छोड़ें",
            ["LocalFiles"] = "स्थानीय कंप्यूटर",
            ["RemoteFiles"] = "रिमोट कंप्यूटर",
            ["UpFolder"] = "ऊपर",
            ["Refresh"] = "रीफ्रेश",
            ["Upload"] = "अपलोड",
            ["Download"] = "डाउनलोड",
            ["NewFolder"] = "नया फ़ोल्डर",
            ["Delete"] = "हटाएं",
            ["FileReady"] = "फाइल ट्रांसफर के लिए तैयार",
            ["FileUploading"] = "अपलोड हो रहा है",
            ["FileDownloading"] = "डाउनलोड हो रहा है",
            ["FileError"] = "त्रुटि",
            ["ColName"] = "नाम",
            ["ColSize"] = "आकार",
            ["ColModified"] = "संशोधित",
            ["ColType"] = "प्रकार",
            ["ColAlias"] = "डिवाइस नाम",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "होस्ट / आईपी पता",
            ["ColGroup"] = "समूह",
            ["ColMac"] = "मैक पता (WOL)",
            ["ColAuth"] = "पहुंच",
            ["ColActions"] = "कार्रवाई",
            ["AuthSavedPwd"] = "पासवर्ड सहेजा",
            ["AuthPinOnly"] = "PIN / सहमति",
            ["DefaultGroup"] = "वर्कस्टेशन",
            ["DefaultDeviceName"] = "रिमोट पीसी",
            ["AddDevice"] = "डिवाइस जोड़ें",
            ["WakeOnLan"] = "जगाएं",
            ["DeleteBtn"] = "हटाएं",
            ["HintAlias"] = "डिवाइस नाम",
            ["HintStormId"] = "STORM ID (9 अंक)",
            ["HintHost"] = "होस्ट / IP / SC1 कोड",
            ["HintMac"] = "MAC पता (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "समूह",
            ["AddDevicePwdLabel"] = "स्थायी पासवर्ड (वैकल्पिक, बिना PIN लॉगिन)",
            ["RelayServerUrl"] = "STORM CONNECT रिले URL (WSS)",
            ["DirectTcpPort"] = "डायरेक्ट LAN / TCP पोर्ट",
            ["EnableRelay"] = "क्लाउड रिले फ़ॉलबैक सक्षम करें",
            ["SaveNetworkBtn"] = "नेटवर्क सहेजें",
            ["EmbeddedRelay"] = "इस पीसी पर अंतर्निहित टीम रिले हब चलाएं",
            ["StartHub"] = "लोकल हब शुरू करें",
            ["StopHub"] = "हब रोकें",
            ["HubStopped"] = "रुका हुआ",
            ["HubListening"] = "सक्रिय:",
            ["DeployNote"] = "अपने निजी सर्वर के लिए deploy/ फ़ोल्डर (Docker / systemd / Nginx) उपयोग करें।",
            ["UnattendedPwd"] = "अनअटेंडेड एक्सेस पासवर्ड",
            ["SavePassword"] = "पासवर्ड सहेजें",
            ["ClearPassword"] = "साफ करें",
            ["PermControl"] = "माउस और कीबोर्ड नियंत्रण की अनुमति दें",
            ["PermClipboard"] = "क्लिपबोर्ड सिंक की अनुमति दें",
            ["PermFiles"] = "फाइल ट्रांसफर की अनुमति दें",
            ["PermAudio"] = "ऑडियो स्ट्रीमिंग की अनुमति दें",
            ["PermSystem"] = "सिस्टम क्रियाओं की अनुमति दें",
            ["UiScale"] = "इंटरफेस स्केल",
            ["AuditLogTitle"] = "सुरक्षा और कनेक्शन लॉग",
            ["ColTime"] = "तारीख और समय",
            ["ColPeer"] = "डिवाइस",
            ["ColMode"] = "चैनल",
            ["ColEvent"] = "घटना",
            ["AuditOutgoingConnected"] = "आउटगोइंग कनेक्शन स्थापित",
            ["AuditIncomingConnected"] = "इनकमिंग कनेक्शन स्वीकृत",
            ["ModeLanDirect"] = "LAN डायरेक्ट",
            ["ModeDirectIp"] = "डायरेक्ट IP",
            ["ModeWssRelay"] = "WSS रिले",
            ["ModeP2pUdp"] = "P2P डायरेक्ट",
            ["CheckUpdates"] = "अपडेट",
            ["About"] = "परिचय",
            ["TipLang"] = "इंटरफेस भाषा",
            ["TipTheme"] = "थीम गतिशील रूप से बदलें",
            ["TipAccent"] = "एक्सेंट रंग बदलें",
            ["TipFont"] = "फ़ॉन्ट गतिशील रूप से बदलें",
            ["TipUpdates"] = "अपडेट जांचें",
            ["TipAbout"] = "STORM CONNECT के बारे में",
            ["ConsentTitle"] = "आने वाला कनेक्शन अनुरोध",
            ["ConsentPermControl"] = "माउस और कीबोर्ड अनुमति",
            ["ConsentPermClipboard"] = "क्लिपबोर्ड सिंक अनुमति",
            ["ConsentPermFiles"] = "फाइल ट्रांसफर अनुमति",
            ["ConsentPermAudio"] = "ऑडियो अनुमति",
            ["AcceptFull"] = "पूर्ण नियंत्रण स्वीकार करें",
            ["AcceptView"] = "केवल देखें",
            ["Decline"] = "अस्वीकार करें",
            ["AuthPromptTitle"] = "रिमोट प्रमाणीकरण",
            ["AuthPromptMsg"] = "PIN या स्थायी पासवर्ड दर्ज करें (मैनुअल अनुरोध के लिए खाली छोड़ें):",
            ["RememberConnectionChk"] = "कनेक्शन और पासवर्ड सहेजें (बिना PIN लॉगिन)",
            ["RememberAliasHint"] = "कनेक्शन नाम (एड्रेस बुक)",
            ["Ok"] = "ठीक है",
            ["Cancel"] = "रद्द करें",
            ["Close"] = "बंद करें",
            ["UpdateAvailableTitle"] = "अपडेट उपलब्ध",
            ["UpdateBtn"] = "अपडेट करें",
            ["LaterBtn"] = "बाद में",
            ["UpToDateMsg"] = "नवीनतम संस्करण पहले से स्थापित है",
            ["UpdateNewAvailable"] = "नया संस्करण उपलब्ध है।",
            ["AboutDesc"] = "STORM इकोसिस्टम के लिए तेज रिमोट डेस्कटॉप, मल्टी-मॉनिटर DXGI, फाइल मैनेजर, ऑडियो, क्लिपबोर्ड, Wake-on-LAN और सर्वरलेस कनेक्शन।",
            ["TrayRestore"] = "STORM CONNECT खोलें",
            ["TrayAbout"] = "परिचय",
            ["TrayExit"] = "बाहर निकलें",
            ["AutoOsLang"] = "सिस्टम (ऑटो)",
            ["NavGuide"] = "निर्देश",
            ["TipToggleSidebar"] = "साइडबार टॉगल करें",
            ["SasFingerprintLabel"] = "सुरक्षा कोड (SAS)",
            ["SubTabAppearance"] = "रूप-रंग",
            ["SubTabSecurity"] = "सुरक्षा",
            ["SubTabAbout"] = "परिचय",
            ["AboutKpiVersion"] = "संस्करण",
            ["AboutKpiPlatform"] = "प्लेटफ़ॉर्म",
            ["AboutKpiProtocol"] = "प्रोटोकॉल",
            ["AboutKpiMode"] = "मोड",
            ["AboutKpiEngine"] = "इंजन",
            ["AboutKpiAccess"] = "पहुंच",
            ["AboutModeInstalled"] = "इंस्टॉल किया गया",
            ["AboutModePortable"] = "पोर्टेबल",
            ["AboutAccessAdmin"] = "प्रशासक",
            ["AboutAccessUser"] = "उपयोगकर्ता",
            ["AboutAckTitle"] = "आभार और इकोसिस्टम",
            ["AboutAckBody"] = ".NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay और STORM HYPER VELVET डिज़ाइन सिस्टम पर निर्मित।",
            ["GuideTitle"] = "त्वरित मार्गदर्शिका",
            ["GuideQuickTitle"] = "1. तेज़ कनेक्शन",
            ["GuideQuickBody"] = "9-अंकीय STORM ID, IP:Port या SC1-... कोड दर्ज करें। LAN डिवाइस अपने आप दिखते हैं।",
            ["GuideAuthTitle"] = "2. सुरक्षा और SAS कोड",
            ["GuideAuthBody"] = "हर सत्र ECDH P-256 + HKDF-SHA256 + AES-256-GCM से सुरक्षित है। दोनों स्क्रीन पर SAS कोड मिलाएं।",
            ["GuideFilesTitle"] = "3. फ़ाइल मैनेजर",
            ["GuideFilesBody"] = "डुअल-पेन मैनेजर उपयोग करें या फ़ाइलें सीधे रिमोट स्क्रीन पर छोड़ें (SHA-256)।",
            ["GuideRelayTitle"] = "4. एम्बेडेड हब और निजी रिले",
            ["GuideRelayBody"] = "एक क्लिक में लोकल हब चालू करें या deploy/ से Docker / systemd / Nginx पर रिले चलाएं।",
            ["GuideAndroidTitle"] = "5. Android क्लाइंट",
            ["GuideAndroidBody"] = "पिंच-ज़ूम, मॉनिटर स्विच, डाउनलोड और ऑटो-अपडेट के साथ मोबाइल नियंत्रण।",
            ["FooterReady"] = "तैयार",
            ["AppearanceNote"] = "भाषा (16 + ऑटो), थीम (9), एक्सेंट (13) और फ़ॉन्ट (11) तुरंत बदलने के लिए ऊपर दिए चयनकर्ताओं का उपयोग करें।",
            ["SubTabSystem"] = "सिस्टम",
            ["SubTabBackup"] = "बैकअप",
            ["AppearancePreviewTitle"] = "लाइव रूप-रंग पूर्वावलोकन",
            ["AppearancePreviewHint"] = "पतले 1px किनारे, बोल्ड फ़ील्ड लेबल, संतुलित बटन और रंगीन आइकन।",
            ["PreviewPrimaryBtn"] = "मुख्य क्रिया",
            ["PreviewEmeraldBtn"] = "पुष्टि करें",
            ["PreviewAmberBtn"] = "ध्यान दें",
            ["PreviewDangerBtn"] = "डिस्कनेक्ट",
            ["ScaleAuto"] = "ऑटो (100%)",
            ["ReducedMotionLabel"] = "कम गति (एनीमेशन बंद करें)",
            ["SystemGeneralTitle"] = "सामान्य STORM सिस्टम",
            ["SystemAppTitle"] = "STORM CONNECT सुरक्षा और पहुँच",
            ["CloseToTrayLabel"] = "विंडो बंद करने [X] पर सिस्टम ट्रे में छोटा करें",
            ["StartMinimizedLabel"] = "सिस्टम ट्रे में छोटा प्रारंभ करें",
            ["SyncEcoProfileLabel"] = "STORM प्रोफ़ाइल के साथ थीम, रंग, फ़ॉन्ट, भाषा और स्केल सिंक करें",
            ["AutoUpdateIntervalLabel"] = "स्वतः अपडेट जाँच अंतराल (घंटे)",
            ["OpenDataFolderBtn"] = "डेटा फ़ोल्डर खोलें",
            ["BackupOverviewTitle"] = "कॉन्फ़िगरेशन बैकअप और पुनर्स्थापना",
            ["BackupOverviewDesc"] = "STORM CONNECT सेटिंग्स को JSON में निर्यात या आयात करें। स्थानीय पासवर्ड सुरक्षा के लिए बाहर रखे जाते हैं।",
            ["BackupLayersTitle"] = "शामिल डेटा स्तर",
            ["BackupIncludeBook"] = "एड्रेस बुक (सहेजे गए पासवर्ड के बिना)",
            ["BackupIncludeAudit"] = "सत्र ऑडिट लॉग इतिहास",
            ["BackupExportBtn"] = "JSON बैकअप निर्यात करें",
            ["BackupImportBtn"] = "JSON बैकअप आयात करें",
            ["BackupSyncEcoNowBtn"] = "STORM प्रोफ़ाइल सिंक करें",
            ["BackupExportedOk"] = "बैकअप सफलतापूर्वक निर्यात किया गया।",
            ["BackupImportedOk"] = "बैकअप आयात और लागू किया गया।",
            ["BackupImportFailed"] = "बैकअप फ़ाइल आयात करने में विफल।",
            ["EcoProfileSyncedOk"] = "STORM प्रोफ़ाइल के साथ सिंक किया गया।",
            ["GuideSearchPlaceholder"] = "मार्गदर्शिका में खोजें...",
            ["GuideNoMatches"] = "आपकी खोज से कोई अनुभाग मेल नहीं खाता।",
            ["DeleteLabel"] = "हटाएं",
            ["SendLabel"] = "भेजें",
            ["FooterCenterReady"] = "E2EE चैनल तैयार",
        };

        var l_bn = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "উচ্চগতির মাল্টি-মনিটর রিমোট ডেস্কটপ, ফাইল ট্রান্সফার ও সার্ভারলেস রিলে",
            ["NavDashboard"] = "সংযোগ",
            ["NavViewer"] = "রিমোট সেশন",
            ["NavFiles"] = "ফাইল ম্যানেজার",
            ["NavAddressBook"] = "ঠিকানা বই",
            ["NavNetwork"] = "নেটওয়ার্ক ও রিলে",
            ["NavSettings"] = "সেটিংস ও নিরাপত্তা",
            ["MyStormId"] = "আপনার STORM ID",
            ["CopyId"] = "ID কপি করুন",
            ["CopyInvite"] = "আমন্ত্রণ কোড কপি করুন",
            ["Copied"] = "কপি হয়েছে!",
            ["OneTimePin"] = "ওয়ান-টাইম PIN",
            ["RefreshPin"] = "PIN রিফ্রেশ করুন",
            ["IncomingStatus"] = "আগত অ্যাক্সেস",
            ["EnableUnattendedLogin"] = "পাসওয়ার্ড লগইন চালু করুন",
            ["UnattendedSetBadge"] = "স্থায়ী পাসওয়ার্ড সেট করা আছে",
            ["UnattendedNotSetBadge"] = "পাসওয়ার্ড সেট করা হয়নি",
            ["RelayOnline"] = "Mesh / Relay অনলাইন",
            ["RelayOffline"] = "সরাসরি LAN / IPv6 প্রস্তুত",
            ["ActiveIncoming"] = "সক্রিয় অতিথি",
            ["QuickConnectTitle"] = "রিমোট ডিভাইসে সংযোগ করুন",
            ["TargetPlaceholder"] = "STORM ID, IP:Port, [IPv6]:Port বা SC1-... কোড লিখুন",
            ["ConnectBtn"] = "সংযোগ করুন",
            ["DisconnectBtn"] = "বিচ্ছিন্ন করুন",
            ["ConnMethodLabel"] = "সংযোগের পদ্ধতি",
            ["MethodAuto"] = "স্বয়ংক্রিয় (LAN / IPv6 / UPnP / Relay)",
            ["MethodDirect"] = "সরাসরি LAN / VPN / IP",
            ["MethodInvite"] = "সরাসরি আমন্ত্রণ কোড (SC1-...)",
            ["MethodRelay"] = "ক্লাউড / লোকাল রিলে (WSS)",
            ["StatusReady"] = "প্রস্তুত। ৯-অঙ্কের STORM ID, IP বা SC1-... কোড লিখুন।",
            ["StatusConnectingDirect"] = "সরাসরি সংযোগ হচ্ছে (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "LAN এর মাধ্যমে সংযোগ হচ্ছে...",
            ["StatusConnectingInvite"] = "আমন্ত্রণ কোড দিয়ে সংযোগ হচ্ছে...",
            ["StatusConnectingRelay"] = "STORM CONNECT Relay এর মাধ্যমে সংযোগ হচ্ছে...",
            ["StatusWaitingConsent"] = "রিমোট ব্যবহারকারীর অনুমোদনের অপেক্ষা...",
            ["StatusDeclinedByHost"] = "রিমোট ব্যবহারকারী সংযোগ প্রত্যাখ্যান করেছেন।",
            ["StatusConnectedSimple"] = "সংযুক্ত",
            ["StatusIncomingDisabled"] = "রিমোট হোস্টে আগত সংযোগ বন্ধ আছে।",
            ["StatusMissingChallenge"] = "হোস্ট থেকে অথেন্টিকেশন চ্যালেঞ্জ পাওয়া যায়নি।",
            ["StatusInvalidChallenge"] = "অবৈধ অথেন্টিকেশন চ্যালেঞ্জ।",
            ["StatusClosedBeforeAuth"] = "অনুমোদনের আগেই সংযোগ বন্ধ হয়েছে।",
            ["StatusInvalidAuthResp"] = "অবৈধ অথেন্টিকেশন উত্তর।",
            ["StatusWrongPinOrPwd"] = "ভুল PIN বা পাসওয়ার্ড। আবার চেষ্টা করুন।",
            ["StatusWaitingVideo"] = "সংযুক্ত। রিমোট স্ক্রিন লোড হচ্ছে...",
            ["StatusRelayTimeout"] = "রিলে পেয়ারিং সময় শেষ।",
            ["StatusSessionClosed"] = "সেশন বন্ধ হয়েছে",
            ["StatusConnectedTo"] = "{0} এর সাথে সংযুক্ত",
            ["StatusConnected"] = "সংযুক্ত",
            ["StatusDisconnected"] = "বিচ্ছিন্ন",
            ["StatusConnFailed"] = "সংযোগ ব্যর্থ",
            ["StatusPeerNoResponse"] = "রিমোট ডিভাইস সাড়া দেয়নি।",
            ["StatusConnectFirst"] = "ফাইল পাঠাতে আগে সংযোগ করুন।",
            ["StatusWolSent"] = "Wake-on-LAN প্যাকেট পাঠানো হয়েছে",
            ["StatusPwdSaved"] = "স্থায়ী পাসওয়ার্ড সংরক্ষিত হয়েছে।",
            ["StatusPwdCleared"] = "স্থায়ী পাসওয়ার্ড মুছে ফেলা হয়েছে।",
            ["StatusSavedShot"] = "স্ক্রিনশট সংরক্ষিত হয়েছে",
            ["ServerlessCardTitle"] = "সার্ভার ছাড়াই সরাসরি অ্যাক্সেস",
            ["RefreshNetMap"] = "NAT / UPnP রিফ্রেশ",
            ["NotAvailable"] = "উপলব্ধ নয়",
            ["LanDevicesTitle"] = "স্থানীয় নেটওয়ার্কে (LAN) প্রাপ্ত ডিভাইস",
            ["NoLanDevices"] = "স্থানীয় নেটওয়ার্কে STORM CONNECT ডিভাইস খোঁজা হচ্ছে...",
            ["LiveTelemetry"] = "লাইভ পারফরম্যান্স টেলিমেট্রি",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "ডেল্টা",
            ["LabelRtt"] = "RTT",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "মনিটর: কোনো সেশন নেই",
            ["MonitorDisplay"] = "মনিটর {0} ({1}x{2})",
            ["SelectMonitor"] = "মনিটর",
            ["AllMonitors"] = "সব মনিটর ({0}x{1})",
            ["AllMonitorsShort"] = "সব মনিটর",
            ["BtnMoveWindow"] = "উইন্ডো মনিটরে সরান",
            ["TipMoveWindow"] = "সক্রিয় উইন্ডো পরবর্তী মনিটরে সরান",
            ["Qual90"] = "90% আল্ট্রা",
            ["Qual75"] = "75% ভারসাম্যপূর্ণ",
            ["Qual55"] = "55% দ্রুত",
            ["Qual35"] = "35% কম ব্যান্ডউইথ",
            ["AudioToggle"] = "অডিও",
            ["StateOn"] = "চালু",
            ["StateOff"] = "বন্ধ",
            ["Fullscreen"] = "পূর্ণ স্ক্রিন",
            ["CtrlAltDel"] = "টাস্ক ম্যানেজার",
            ["LockRemote"] = "PC লক",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "স্ক্রিনশট",
            ["Chat"] = "সেশন চ্যাট",
            ["ViewerIdle"] = "অপেক্ষমাণ",
            ["NoActiveSession"] = "কোনো সক্রিয় রিমোট সেশন নেই।",
            ["DropFilesHint"] = "তাৎক্ষণিক আপলোডের জন্য এখানে ফাইল ড্রপ করুন",
            ["LocalFiles"] = "স্থানীয় কম্পিউটার",
            ["RemoteFiles"] = "রিমোট কম্পিউটার",
            ["UpFolder"] = "উপরে",
            ["Refresh"] = "রিফ্রেশ",
            ["Upload"] = "আপলোড",
            ["Download"] = "ডাউনলোড",
            ["NewFolder"] = "নতুন ফোল্ডার",
            ["Delete"] = "মুছুন",
            ["FileReady"] = "ফাইল ট্রান্সফারের জন্য প্রস্তুত",
            ["FileUploading"] = "আপলোড হচ্ছে",
            ["FileDownloading"] = "ডাউনলোড হচ্ছে",
            ["FileError"] = "ত্রুটি",
            ["ColName"] = "নাম",
            ["ColSize"] = "আকার",
            ["ColModified"] = "পরিবর্তিত",
            ["ColType"] = "ধরন",
            ["ColAlias"] = "ডিভাইসের নাম",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "হোস্ট / আইপি ঠিকানা",
            ["ColGroup"] = "গ্রুপ",
            ["ColMac"] = "ম্যাক ঠিকানা (WOL)",
            ["ColAuth"] = "অ্যাক্সেস",
            ["ColActions"] = "ক্রিয়া",
            ["AuthSavedPwd"] = "সংরক্ষিত পাসওয়ার্ড",
            ["AuthPinOnly"] = "PIN / অনুমোদন",
            ["DefaultGroup"] = "ওয়ার্কস্টেশন",
            ["DefaultDeviceName"] = "রিমোট PC",
            ["AddDevice"] = "ডিভাইস যোগ করুন",
            ["WakeOnLan"] = "জাগান",
            ["DeleteBtn"] = "মুছুন",
            ["HintAlias"] = "ডিভাইসের নাম",
            ["HintStormId"] = "STORM ID (9 অঙ্ক)",
            ["HintHost"] = "Host / IP / SC1 কোড",
            ["HintMac"] = "MAC ঠিকানা",
            ["HintGroup"] = "গ্রুপ",
            ["AddDevicePwdLabel"] = "স্থায়ী পাসওয়ার্ড (ঐচ্ছিক)",
            ["RelayServerUrl"] = "STORM CONNECT Relay URL (WSS)",
            ["DirectTcpPort"] = "সরাসরি LAN / TCP পোর্ট",
            ["EnableRelay"] = "ক্লাউড রিলে চালু করুন",
            ["SaveNetworkBtn"] = "নেটওয়ার্ক সেটিংস সংরক্ষণ করুন",
            ["EmbeddedRelay"] = "এই PC তে লোকাল রিলে হাব চালান",
            ["StartHub"] = "হাব চালু করুন",
            ["StopHub"] = "হাব বন্ধ করুন",
            ["HubStopped"] = "বন্ধ",
            ["HubListening"] = "শুনছে",
            ["DeployNote"] = "নিজস্ব রিলে সার্ভারের জন্য deploy/ ফোল্ডার ব্যবহার করুন।",
            ["UnattendedPwd"] = "স্থায়ী অ্যাক্সেস পাসওয়ার্ড",
            ["SavePassword"] = "পাসওয়ার্ড সংরক্ষণ করুন",
            ["ClearPassword"] = "মুছুন",
            ["PermControl"] = "মাউস ও কীবোর্ড নিয়ন্ত্রণের অনুমতি দিন",
            ["PermClipboard"] = "ক্লিপবোর্ড সিঙ্কের অনুমতি দিন",
            ["PermFiles"] = "ফাইল ট্রান্সফারের অনুমতি দিন",
            ["PermAudio"] = "অডিওর অনুমতি দিন",
            ["PermSystem"] = "সিস্টেম অ্যাকশনের অনুমতি দিন",
            ["UiScale"] = "ইন্টারফেস স্কেল",
            ["AuditLogTitle"] = "সেশন অডিট লগ",
            ["ColTime"] = "তারিখ ও সময়",
            ["ColPeer"] = "পিয়ার",
            ["ColMode"] = "মোড",
            ["ColEvent"] = "ঘটনা",
            ["AuditOutgoingConnected"] = "আউটগোয়িং সংযোগ স্থাপিত",
            ["AuditIncomingConnected"] = "আগত সংযোগ গৃহীত",
            ["ModeLanDirect"] = "LAN সরাসরি",
            ["ModeDirectIp"] = "সরাসরি IP",
            ["ModeWssRelay"] = "WSS Mesh / Relay",
            ["ModeP2pUdp"] = "P2P সরাসরি",
            ["CheckUpdates"] = "আপডেট",
            ["About"] = "সম্পর্কে",
            ["TipLang"] = "ইন্টারফেস ভাষা",
            ["TipTheme"] = "থিম পরিবর্তন করুন",
            ["TipAccent"] = "অ্যাকসেন্ট রঙ পরিবর্তন করুন",
            ["TipFont"] = "ফন্ট পরিবর্তন করুন",
            ["TipUpdates"] = "আপডেট পরীক্ষা করুন",
            ["TipAbout"] = "STORM CONNECT সম্পর্কে",
            ["ConsentTitle"] = "আগত সংযোগের অনুরোধ",
            ["ConsentPermControl"] = "মাউস ও কীবোর্ড অনুমতি",
            ["ConsentPermClipboard"] = "ক্লিপবোর্ড অনুমতি",
            ["ConsentPermFiles"] = "ফাইল ট্রান্সফার অনুমতি",
            ["ConsentPermAudio"] = "অডিও অনুমতি",
            ["AcceptFull"] = "পূর্ণ নিয়ন্ত্রণ গ্রহণ করুন",
            ["AcceptView"] = "শুধু দেখুন",
            ["Decline"] = "প্রত্যাখ্যান করুন",
            ["AuthPromptTitle"] = "রিমোট অথেন্টিকেশন",
            ["AuthPromptMsg"] = "PIN বা স্থায়ী পাসওয়ার্ড লিখুন (অনুমোদনের জন্য খালি রাখুন):",
            ["RememberConnectionChk"] = "সংযোগ ও পাসওয়ার্ড সংরক্ষণ করুন",
            ["RememberAliasHint"] = "সংযোগের নাম",
            ["Ok"] = "OK",
            ["Cancel"] = "বাতিল",
            ["Close"] = "বন্ধ",
            ["UpdateAvailableTitle"] = "আপডেট উপলব্ধ",
            ["UpdateBtn"] = "আপডেট",
            ["LaterBtn"] = "পরে",
            ["UpToDateMsg"] = "সর্বশেষ সংস্করণ ইনস্টল আছে",
            ["UpdateNewAvailable"] = "নতুন রিলিজ উপলব্ধ।",
            ["AboutDesc"] = "STORM ইকোসিস্টেমের জন্য উচ্চগতির মাল্টি-মনিটর রিমোট ডেস্কটপ, ফাইল ম্যানেজার, অডিও, ক্লিপবোর্ড, Wake-on-LAN এবং এনক্রিপ্টেড রিলে।",
            ["TrayRestore"] = "STORM CONNECT খুলুন",
            ["TrayAbout"] = "সম্পর্কে",
            ["TrayExit"] = "প্রস্থান",
            ["AutoOsLang"] = "সিস্টেম (স্বয়ংক্রিয়)",
            ["NavGuide"] = "নির্দেশিকা",
            ["TipToggleSidebar"] = "সাইডবার টগল করুন",
            ["SasFingerprintLabel"] = "নিরাপত্তা কোড (SAS)",
            ["SubTabAppearance"] = "চেহারা",
            ["SubTabSecurity"] = "নিরাপত্তা",
            ["SubTabAbout"] = "সম্পর্কে",
            ["AboutKpiVersion"] = "সংস্করণ",
            ["AboutKpiPlatform"] = "প্ল্যাটফর্ম",
            ["AboutKpiProtocol"] = "প্রোটোকল",
            ["AboutKpiMode"] = "মোড",
            ["AboutKpiEngine"] = "ইঞ্জিন",
            ["AboutKpiAccess"] = "অ্যাক্সেস",
            ["AboutModeInstalled"] = "ইনস্টল করা",
            ["AboutModePortable"] = "পোর্টেবল",
            ["AboutAccessAdmin"] = "প্রশাসক",
            ["AboutAccessUser"] = "ব্যবহারকারী",
            ["AboutAckTitle"] = "কৃতজ্ঞতা ও ইকোসিস্টেম",
            ["AboutAckBody"] = ".NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay এবং STORM HYPER VELVET ডিজাইন সিস্টেমে নির্মিত।",
            ["GuideTitle"] = "দ্রুত নির্দেশিকা",
            ["GuideQuickTitle"] = "1. দ্রুত সংযোগ",
            ["GuideQuickBody"] = "৯-অঙ্কের STORM ID, IP:Port বা SC1-... কোড লিখুন। LAN ডিভাইস স্বয়ংক্রিয়ভাবে দেখায়।",
            ["GuideAuthTitle"] = "2. নিরাপত্তা ও SAS কোড",
            ["GuideAuthBody"] = "প্রতিটি সেশন ECDH P-256 + HKDF-SHA256 + AES-256-GCM দিয়ে সুরক্ষিত। উভয় স্ক্রিনে SAS কোড মেলান।",
            ["GuideFilesTitle"] = "3. ফাইল ম্যানেজার",
            ["GuideFilesBody"] = "ডুয়াল-পেন ম্যানেজার ব্যবহার করুন অথবা ফাইল সরাসরি রিমোট স্ক্রিনে ড্রপ করুন (SHA-256)।",
            ["GuideRelayTitle"] = "4. লোকাল হাব ও নিজস্ব রিলে",
            ["GuideRelayBody"] = "এক ক্লিকে লোকাল হাব চালু করুন অথবা deploy/ থেকে নিজের TLS রিলে চালান।",
            ["GuideAndroidTitle"] = "5. Android ক্লায়েন্ট",
            ["GuideAndroidBody"] = "পিঞ্চ-জুম, মনিটর সুইচ, ডাউনলোড ও অটো-আপডেট সহ মোবাইল কন্ট্রোল।",
            ["FooterReady"] = "প্রস্তুত",
            ["AppearanceNote"] = "ভাষা (16 + স্বয়ংক্রিয়), থিম (9), অ্যাকসেন্ট (13) ও ফন্ট (11) পরিবর্তন করতে উপরের সিলেক্টরগুলো ব্যবহার করুন।",
            ["SubTabSystem"] = "সিস্টেম",
            ["SubTabBackup"] = "ব্যাকআপ",
            ["AppearancePreviewTitle"] = "লাইভ চেহারা প্রিভিউ",
            ["AppearancePreviewHint"] = "পাতলা 1px বর্ডার, বোল্ড ফিল্ড লেবেল, সুষম বোতাম এবং রঙিন আইকন।",
            ["PreviewPrimaryBtn"] = "প্রধান কাজ",
            ["PreviewEmeraldBtn"] = "নিশ্চিত করুন",
            ["PreviewAmberBtn"] = "সতর্কতা",
            ["PreviewDangerBtn"] = "বিচ্ছিন্ন করুন",
            ["ScaleAuto"] = "স্বয়ংক্রিয় (100%)",
            ["ReducedMotionLabel"] = "কম গতি (অ্যানিমেশন বন্ধ করুন)",
            ["SystemGeneralTitle"] = "সাধারণ STORM সিস্টেম",
            ["SystemAppTitle"] = "STORM CONNECT নিরাপত্তা ও অ্যাক্সেস",
            ["CloseToTrayLabel"] = "উইন্ডো বন্ধ করলে [X] সিস্টেম ট্রেতে রাখুন",
            ["StartMinimizedLabel"] = "সিস্টেম ট্রেতে ছোট করে শুরু করুন",
            ["SyncEcoProfileLabel"] = "STORM প্রোফাইলের সাথে থিম, রঙ, ফন্ট, ভাষা ও স্কেল সিঙ্ক করুন",
            ["AutoUpdateIntervalLabel"] = "স্বয়ংক্রিয় আপডেট যাচাইয়ের ব্যবধান (ঘণ্টা)",
            ["OpenDataFolderBtn"] = "ডেটা ফোল্ডার খুলুন",
            ["BackupOverviewTitle"] = "সেটিংস ব্যাকআপ ও পুনরুদ্ধার",
            ["BackupOverviewDesc"] = "STORM CONNECT সেটিংস JSON হিসেবে এক্সপোর্ট বা ইমপোর্ট করুন। নিরাপত্তার জন্য স্থানীয় পাসওয়ার্ড বাদ দেওয়া হয়।",
            ["BackupLayersTitle"] = "অন্তর্ভুক্ত ডেটা স্তর",
            ["BackupIncludeBook"] = "অ্যাড্রেস বুক (সংরক্ষিত পাসওয়ার্ড ছাড়া)",
            ["BackupIncludeAudit"] = "সেশন অডিট লগ ইতিহাস",
            ["BackupExportBtn"] = "JSON ব্যাকআপ এক্সপোর্ট",
            ["BackupImportBtn"] = "JSON ব্যাকআপ ইমপোর্ট",
            ["BackupSyncEcoNowBtn"] = "STORM প্রোফাইল সিঙ্ক করুন",
            ["BackupExportedOk"] = "ব্যাকআপ সফলভাবে এক্সপোর্ট হয়েছে।",
            ["BackupImportedOk"] = "ব্যাকআপ ইমপোর্ট ও প্রয়োগ হয়েছে।",
            ["BackupImportFailed"] = "ব্যাকআপ ফাইল ইমপোর্ট ব্যর্থ হয়েছে।",
            ["EcoProfileSyncedOk"] = "STORM প্রোফাইলের সাথে সিঙ্ক সম্পন্ন হয়েছে।",
            ["GuideSearchPlaceholder"] = "নির্দেশিকায় খুঁজুন...",
            ["GuideNoMatches"] = "আপনার অনুসন্ধানের সাথে কোনো অংশ মেলেনি।",
            ["DeleteLabel"] = "মুছুন",
            ["SendLabel"] = "পাঠান",
            ["FooterCenterReady"] = "E2EE চ্যানেল প্রস্তুত",
        };

        var l_ja = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "高速マルチモニターリモートデスクトップ・ファイル転送・直接接続",
            ["NavDashboard"] = "接続",
            ["NavViewer"] = "リモート画面",
            ["NavFiles"] = "ファイル管理",
            ["NavAddressBook"] = "アドレス帳",
            ["NavNetwork"] = "ネットワーク・リレー",
            ["NavSettings"] = "設定・セキュリティ",
            ["MyStormId"] = "自分の STORM ID",
            ["CopyId"] = "IDをコピー",
            ["CopyInvite"] = "招待コードをコピー",
            ["Copied"] = "コピー完了!",
            ["OneTimePin"] = "ワンタイム PIN",
            ["RefreshPin"] = "PIN更新",
            ["IncomingStatus"] = "着信アクセス許可",
            ["EnableUnattendedLogin"] = "固定パスワードでのログインを有効化",
            ["UnattendedSetBadge"] = "固定パスワード設定済み",
            ["UnattendedNotSetBadge"] = "パスワード未設定",
            ["RelayOnline"] = "サーバーレスメッシュ / リレーオンライン",
            ["RelayOffline"] = "LAN / IPv6 ダイレクト待機中",
            ["ActiveIncoming"] = "接続中のゲスト",
            ["QuickConnectTitle"] = "リモートデバイスへ接続",
            ["TargetPlaceholder"] = "STORM ID、IP:ポート、[IPv6]:ポート または SC1-... 招待コード",
            ["ConnectBtn"] = "接続",
            ["DisconnectBtn"] = "切断",
            ["ConnMethodLabel"] = "接続方式",
            ["MethodAuto"] = "自動 (LAN / IPv6 / UPnP / リレー)",
            ["MethodDirect"] = "直接 LAN / VPN / IP (サーバー不要)",
            ["MethodInvite"] = "直接招待コード (SC1-... サーバー不要)",
            ["MethodRelay"] = "クラウド / ローカルリレー (WSS)",
            ["StatusReady"] = "準備完了。9桁の STORM ID、IP:ポート、または SC1-... を入力してください。",
            ["StatusConnectingDirect"] = "直接接続中 (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "LAN ダイレクトで接続中...",
            ["StatusConnectingInvite"] = "招待コードで接続中...",
            ["StatusConnectingRelay"] = "STORM CONNECT リレー経由で接続中...",
            ["StatusWaitingConsent"] = "リモートユーザーの承認待ち...",
            ["StatusDeclinedByHost"] = "リモートユーザーに接続を拒否されました。",
            ["StatusConnectedSimple"] = "接続完了",
            ["StatusIncomingDisabled"] = "リモートホストで着信接続が無効です。",
            ["StatusMissingChallenge"] = "ホストからの認証チャレンジがありません。",
            ["StatusInvalidChallenge"] = "認証チャレンジが無効です。",
            ["StatusClosedBeforeAuth"] = "認証完了前に接続が閉じられました。",
            ["StatusInvalidAuthResp"] = "認証応答が無効です。",
            ["StatusWrongPinOrPwd"] = "PIN またはパスワードが正しくありません。再入力するかホストの承認をお待ちください。",
            ["StatusWaitingVideo"] = "接続済み。リモート画面を読み込み中...",
            ["StatusRelayTimeout"] = "リレーのペアリングがタイムアウトしました。",
            ["StatusSessionClosed"] = "セッションが終了しました",
            ["StatusConnectedTo"] = "{0} に接続しました",
            ["StatusConnected"] = "接続済み",
            ["StatusDisconnected"] = "切断済み",
            ["StatusConnFailed"] = "接続エラー",
            ["StatusPeerNoResponse"] = "リモートデバイスから応答がありません (オフライン)。",
            ["StatusConnectFirst"] = "ファイルを送信する前に接続してください。",
            ["StatusWolSent"] = "Wake-on-LAN パケットを送信しました:",
            ["StatusPwdSaved"] = "固定パスワードを保存しました (DPAPI + PBKDF2)。",
            ["StatusPwdCleared"] = "固定パスワードを削除しました。",
            ["StatusSavedShot"] = "スクリーンショットを保存しました",
            ["ServerlessCardTitle"] = "サーバー不要ダイレクトアクセス (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "NAT / UPnP 更新",
            ["NotAvailable"] = "利用不可",
            ["LanDevicesTitle"] = "ローカルネットワーク上のデバイス (LAN)",
            ["NoLanDevices"] = "LAN 内の STORM CONNECT デバイスを検索中...",
            ["LiveTelemetry"] = "リアルタイムパフォーマンス計測",
            ["UnitMs"] = "ms",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "差分",
            ["LabelRtt"] = "応答",
            ["LabelFps"] = "FPS",
            ["MonitorNone"] = "モニター: 未接続",
            ["MonitorDisplay"] = "モニター {0} ({1}x{2})",
            ["SelectMonitor"] = "モニター",
            ["AllMonitors"] = "すべてのモニター ({0}x{1})",
            ["AllMonitorsShort"] = "すべてのモニター",
            ["BtnMoveWindow"] = "ウィンドウを画面移動",
            ["TipMoveWindow"] = "アクティブウィンドウを次のモニターへ移動",
            ["Qual90"] = "90% 高画質",
            ["Qual75"] = "75% バランス",
            ["Qual55"] = "55% 高速",
            ["Qual35"] = "35% 低帯域幅",
            ["AudioToggle"] = "音声",
            ["StateOn"] = "有効",
            ["StateOff"] = "無効",
            ["Fullscreen"] = "全画面",
            ["CtrlAltDel"] = "タスクマネージャー",
            ["LockRemote"] = "ロック",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "撮影",
            ["Chat"] = "チャット",
            ["ViewerIdle"] = "待機中",
            ["NoActiveSession"] = "アクティブなセッションがありません。ダッシュボードから接続してください。",
            ["DropFilesHint"] = "ファイルをドラッグ＆ドロップして即座にアップロード",
            ["LocalFiles"] = "ローカル PC",
            ["RemoteFiles"] = "リモート PC",
            ["UpFolder"] = "上へ",
            ["Refresh"] = "更新",
            ["Upload"] = "アップロード",
            ["Download"] = "ダウンロード",
            ["NewFolder"] = "新規フォルダ",
            ["Delete"] = "削除",
            ["FileReady"] = "ファイル転送準備完了 (ドラッグ＆ドロップ対応)",
            ["FileUploading"] = "送信中",
            ["FileDownloading"] = "受信中",
            ["FileError"] = "エラー",
            ["ColName"] = "名前",
            ["ColSize"] = "サイズ",
            ["ColModified"] = "更新日時",
            ["ColType"] = "種類",
            ["ColAlias"] = "デバイス名",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "ホスト / IPアドレス",
            ["ColGroup"] = "グループ",
            ["ColMac"] = "MACアドレス (WOL)",
            ["ColAuth"] = "認証",
            ["ColActions"] = "操作",
            ["AuthSavedPwd"] = "パスワード保存済",
            ["AuthPinOnly"] = "PIN / 承認",
            ["DefaultGroup"] = "ワークステーション",
            ["DefaultDeviceName"] = "リモートPC",
            ["AddDevice"] = "デバイス追加",
            ["WakeOnLan"] = "起動",
            ["DeleteBtn"] = "削除",
            ["HintAlias"] = "デバイス名",
            ["HintStormId"] = "STORM ID (9桁)",
            ["HintHost"] = "ホスト / IP / SC1 コード",
            ["HintMac"] = "MACアドレス (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "グループ",
            ["AddDevicePwdLabel"] = "固定アクセスパスワード (任意・PINなしで自動ログイン)",
            ["RelayServerUrl"] = "STORM CONNECT リレー URL (WSS)",
            ["DirectTcpPort"] = "直接 LAN / TCP ポート",
            ["EnableRelay"] = "クラウドリレーフォールバックを使用",
            ["SaveNetworkBtn"] = "ネットワーク設定を保存",
            ["EmbeddedRelay"] = "この PC で内蔵チームリレーハブを実行",
            ["StartHub"] = "ハブ開始",
            ["StopHub"] = "ハブ停止",
            ["HubStopped"] = "停止",
            ["HubListening"] = "待機中:",
            ["DeployNote"] = "独自サーバー構築には deploy/ フォルダ (Docker / systemd / Nginx) をご利用ください。",
            ["UnattendedPwd"] = "無人アクセス用パスワード",
            ["SavePassword"] = "保存",
            ["ClearPassword"] = "消去",
            ["PermControl"] = "マウス・キーボード操作を許可",
            ["PermClipboard"] = "双方向クリップボード同期を許可",
            ["PermFiles"] = "ファイル転送を許可",
            ["PermAudio"] = "音声ストリーミングを許可",
            ["PermSystem"] = "システム操作を許可 (ロック / タスクマネージャー)",
            ["UiScale"] = "UI スケール",
            ["AuditLogTitle"] = "セキュリティ・接続監査ログ",
            ["ColTime"] = "日時",
            ["ColPeer"] = "接続先",
            ["ColMode"] = "チャネル",
            ["ColEvent"] = "イベント",
            ["AuditOutgoingConnected"] = "発信接続が確立されました",
            ["AuditIncomingConnected"] = "着信接続を承認しました",
            ["ModeLanDirect"] = "LAN 直接",
            ["ModeDirectIp"] = "直接 IP",
            ["ModeWssRelay"] = "WSS リレー",
            ["ModeP2pUdp"] = "P2P 直接",
            ["CheckUpdates"] = "更新確認",
            ["About"] = "情報",
            ["TipLang"] = "表示言語",
            ["TipTheme"] = "テーマを動的に切替",
            ["TipAccent"] = "アクセントカラー切替",
            ["TipFont"] = "フォントを動的に切替",
            ["TipUpdates"] = "アップデートを確認",
            ["TipAbout"] = "STORM CONNECT について",
            ["ConsentTitle"] = "着信接続リクエスト",
            ["ConsentPermControl"] = "マウスとキーボードを許可",
            ["ConsentPermClipboard"] = "クリップボードを許可",
            ["ConsentPermFiles"] = "ファイル転送を許可",
            ["ConsentPermAudio"] = "音声を許可",
            ["AcceptFull"] = "フル操作を許可",
            ["AcceptView"] = "閲覧のみ",
            ["Decline"] = "拒否",
            ["AuthPromptTitle"] = "リモート認証",
            ["AuthPromptMsg"] = "PIN または固定パスワードを入力 (空欄で相手への確認リクエスト):",
            ["RememberConnectionChk"] = "接続とパスワードを保存 (次回から PIN 不要)",
            ["RememberAliasHint"] = "接続名 (アドレス帳)",
            ["Ok"] = "OK",
            ["Cancel"] = "キャンセル",
            ["Close"] = "閉じる",
            ["UpdateAvailableTitle"] = "アップデート利用可能",
            ["UpdateBtn"] = "更新",
            ["LaterBtn"] = "後で",
            ["UpToDateMsg"] = "最新バージョンがインストールされています",
            ["UpdateNewAvailable"] = "新しいバージョンがあります。",
            ["AboutDesc"] = "STORM エコシステム向けの高速リモートデスクトップ、マルチモニター DXGI、ファイル転送、音声、クリップボード、Wake-on-LAN、サーバーレス接続ツールです。",
            ["TrayRestore"] = "STORM CONNECT を開く",
            ["TrayAbout"] = "情報",
            ["TrayExit"] = "終了",
            ["AutoOsLang"] = "システム (自動)",
            ["NavGuide"] = "ガイド",
            ["TipToggleSidebar"] = "サイドバーを切り替え",
            ["SasFingerprintLabel"] = "セキュリティコード (SAS)",
            ["SubTabAppearance"] = "外観",
            ["SubTabSecurity"] = "セキュリティ",
            ["SubTabAbout"] = "概要",
            ["AboutKpiVersion"] = "バージョン",
            ["AboutKpiPlatform"] = "プラットフォーム",
            ["AboutKpiProtocol"] = "プロトコル",
            ["AboutKpiMode"] = "モード",
            ["AboutKpiEngine"] = "エンジン",
            ["AboutKpiAccess"] = "権限",
            ["AboutModeInstalled"] = "インストール版",
            ["AboutModePortable"] = "ポータブル版",
            ["AboutAccessAdmin"] = "管理者",
            ["AboutAccessUser"] = "ユーザー",
            ["AboutAckTitle"] = "謝辞とエコシステム",
            ["AboutAckBody"] = ".NET 10, WPF, DXGI, ECDH P-256, AES-256-GCM, WSS Relay および STORM HYPER VELVET デザインシステムで構築。",
            ["GuideTitle"] = "クイックガイド",
            ["GuideQuickTitle"] = "1. 高速接続",
            ["GuideQuickBody"] = "9桁のSTORM ID、IP:Port、またはSC1-...招待コードを入力します。LAN内の端末は自動表示されます。",
            ["GuideAuthTitle"] = "2. セキュリティとSASコード",
            ["GuideAuthBody"] = "すべてのセッションはECDH P-256 + HKDF-SHA256 + AES-256-GCMで保護されます。両画面のSASコードを確認してください。",
            ["GuideFilesTitle"] = "3. ファイルマネージャー",
            ["GuideFilesBody"] = "2ペイン表示またはリモート画面へのドラッグ&ドロップでSHA-256検証付き転送ができます。",
            ["GuideRelayTitle"] = "4. 内蔵ハブと独自リレー",
            ["GuideRelayBody"] = "ワンクリックでローカルハブを起動、またはdeploy/のDocker / systemd / Nginxで独自リレーを構築できます。",
            ["GuideAndroidTitle"] = "5. Androidクライアント",
            ["GuideAndroidBody"] = "ピンチズーム、モニター切替、ダウンロード、自動更新に対応したモバイルクライアント。",
            ["FooterReady"] = "準備完了",
            ["AppearanceNote"] = "ヘッダーのセレクターで言語 (16 + 自動)、テーマ (9)、アクセント (13)、フォント (11) を即座に切り替えられます。",
            ["SubTabSystem"] = "システム",
            ["SubTabBackup"] = "バックアップ",
            ["AppearancePreviewTitle"] = "ライブ外観プレビュー",
            ["AppearancePreviewHint"] = "繊細な1pxベベル、太字の項目名、調和のとれたボタン、多色アイコン。",
            ["PreviewPrimaryBtn"] = "メイン操作",
            ["PreviewEmeraldBtn"] = "確認",
            ["PreviewAmberBtn"] = "注意",
            ["PreviewDangerBtn"] = "切断",
            ["ScaleAuto"] = "自動 (100%)",
            ["ReducedMotionLabel"] = "視差効果を減らす (アニメーションを無効化)",
            ["SystemGeneralTitle"] = "STORM 共通設定",
            ["SystemAppTitle"] = "STORM CONNECT セキュリティとアクセス",
            ["CloseToTrayLabel"] = "ウィンドウを閉じる [X] ときにシステムトレイへ格納",
            ["StartMinimizedLabel"] = "システムトレイに最小化して起動",
            ["SyncEcoProfileLabel"] = "テーマ・アクセント・フォント・言語・拡大率をSTORMと同期",
            ["AutoUpdateIntervalLabel"] = "自動更新確認間隔 (時間)",
            ["OpenDataFolderBtn"] = "データフォルダを開く",
            ["BackupOverviewTitle"] = "設定のバックアップと復元",
            ["BackupOverviewDesc"] = "STORM CONNECTの設定をJSON形式でエクスポート・インポートします。端末固有のパスワードは安全のため除外されます。",
            ["BackupLayersTitle"] = "含めるデータ",
            ["BackupIncludeBook"] = "アドレス帳 (保存済みパスワードを除く)",
            ["BackupIncludeAudit"] = "セッション監査ログ履歴",
            ["BackupExportBtn"] = "JSONをエクスポート",
            ["BackupImportBtn"] = "JSONをインポート",
            ["BackupSyncEcoNowBtn"] = "STORMプロファイルを同期",
            ["BackupExportedOk"] = "バックアップを正常に保存しました。",
            ["BackupImportedOk"] = "バックアップをインポートして適用しました。",
            ["BackupImportFailed"] = "バックアップのインポートに失敗しました。",
            ["EcoProfileSyncedOk"] = "STORMエコシステムプロファイルと同期しました。",
            ["GuideSearchPlaceholder"] = "ガイド内を検索...",
            ["GuideNoMatches"] = "一致するガイド項目がありません。",
            ["DeleteLabel"] = "削除",
            ["SendLabel"] = "送信",
            ["FooterCenterReady"] = "E2EE 準備完了",
        };

        var l_zh = new Dictionary<string, string>
        {
            ["AppSubtitle"] = "高速多显示器远程桌面、文件传输与无服务器直连套件",
            ["NavDashboard"] = "连接",
            ["NavViewer"] = "远程桌面",
            ["NavFiles"] = "文件管理",
            ["NavAddressBook"] = "地址簿",
            ["NavNetwork"] = "网络与中继",
            ["NavSettings"] = "设置与安全",
            ["MyStormId"] = "您的 STORM ID",
            ["CopyId"] = "复制 ID",
            ["CopyInvite"] = "复制邀请码",
            ["Copied"] = "已复制!",
            ["OneTimePin"] = "一次性 PIN",
            ["RefreshPin"] = "刷新 PIN",
            ["IncomingStatus"] = "允许传入连接",
            ["EnableUnattendedLogin"] = "启用固定密码登录",
            ["UnattendedSetBadge"] = "已设置固定密码",
            ["UnattendedNotSetBadge"] = "未设置密码",
            ["RelayOnline"] = "无服务器网格 / 中继在线",
            ["RelayOffline"] = "局域网直连 / IPv6 就绪",
            ["ActiveIncoming"] = "当前访客",
            ["QuickConnectTitle"] = "连接到远程设备",
            ["TargetPlaceholder"] = "输入 STORM ID, IP:端口, [IPv6]:端口 或 SC1-... 邀请码",
            ["ConnectBtn"] = "连接",
            ["DisconnectBtn"] = "断开",
            ["ConnMethodLabel"] = "连接方式",
            ["MethodAuto"] = "自动 (LAN / IPv6 / UPnP / 中继)",
            ["MethodDirect"] = "直连 LAN / VPN / IP (无服务器)",
            ["MethodInvite"] = "直接邀请码 (SC1-... 无服务器)",
            ["MethodRelay"] = "云端 / 本地 WSS 中继",
            ["StatusReady"] = "就绪。请输入 9 位 STORM ID、IP:端口、IPv6 或 SC1-... 邀请码。",
            ["StatusConnectingDirect"] = "正在直连 (TCP/IPv6/VPN)...",
            ["StatusConnectingLan"] = "正在通过局域网直连...",
            ["StatusConnectingInvite"] = "正在通过邀请码直连...",
            ["StatusConnectingRelay"] = "正在通过 STORM CONNECT 中继连接...",
            ["StatusWaitingConsent"] = "等待远程用户确认...",
            ["StatusDeclinedByHost"] = "远程用户已拒绝连接。",
            ["StatusConnectedSimple"] = "已连接",
            ["StatusIncomingDisabled"] = "远程主机已禁用传入连接。",
            ["StatusMissingChallenge"] = "缺少主机验证质询。",
            ["StatusInvalidChallenge"] = "主机验证质询无效。",
            ["StatusClosedBeforeAuth"] = "验证完成前连接已关闭。",
            ["StatusInvalidAuthResp"] = "验证响应无效。",
            ["StatusWrongPinOrPwd"] = "PIN 或密码错误，请重试或等待对方确认。",
            ["StatusWaitingVideo"] = "已连接，正在加载远程屏幕画面...",
            ["StatusRelayTimeout"] = "中继配对超时。",
            ["StatusSessionClosed"] = "会话已关闭",
            ["StatusConnectedTo"] = "已连接到 {0}",
            ["StatusConnected"] = "已连接",
            ["StatusDisconnected"] = "已断开",
            ["StatusConnFailed"] = "连接失败",
            ["StatusPeerNoResponse"] = "远程设备无响应(离线或不可达)。",
            ["StatusConnectFirst"] = "请先连接到远程设备再传输文件。",
            ["StatusWolSent"] = "已发送 Wake-on-LAN 唤醒包到",
            ["StatusPwdSaved"] = "固定密码已保存 (DPAPI + PBKDF2)。",
            ["StatusPwdCleared"] = "固定密码已清除。",
            ["StatusSavedShot"] = "截图已保存",
            ["ServerlessCardTitle"] = "无服务器直连 (LAN / VPN / IPv6 / UPnP / STUN)",
            ["RefreshNetMap"] = "刷新 NAT / UPnP",
            ["NotAvailable"] = "不可用",
            ["LanDevicesTitle"] = "局域网中发现的设备 (LAN)",
            ["NoLanDevices"] = "正在局域网中搜索 STORM CONNECT 设备...",
            ["LiveTelemetry"] = "实时性能遥测",
            ["UnitMs"] = "毫秒",
            ["UnitMbps"] = "Mbps",
            ["LabelDelta"] = "增量",
            ["LabelRtt"] = "延迟",
            ["LabelFps"] = "帧率",
            ["MonitorNone"] = "显示器: 未连接",
            ["MonitorDisplay"] = "显示器 {0} ({1}x{2})",
            ["SelectMonitor"] = "显示器",
            ["AllMonitors"] = "所有显示器 ({0}x{1})",
            ["AllMonitorsShort"] = "所有显示器",
            ["BtnMoveWindow"] = "移动窗口至显示器",
            ["TipMoveWindow"] = "将远程活动窗口移动到下一个显示器",
            ["Qual90"] = "90% 超清",
            ["Qual75"] = "75% 均衡",
            ["Qual55"] = "55% 极速",
            ["Qual35"] = "35% 低带宽模式",
            ["AudioToggle"] = "音频",
            ["StateOn"] = "已启用",
            ["StateOff"] = "已停用",
            ["Fullscreen"] = "全屏",
            ["CtrlAltDel"] = "任务管理器",
            ["LockRemote"] = "锁屏",
            ["WinRun"] = "Win+R",
            ["AltTab"] = "Alt+Tab",
            ["Screenshot"] = "截图",
            ["Chat"] = "会话聊天",
            ["ViewerIdle"] = "空闲",
            ["NoActiveSession"] = "当前无活动远程会话。请从连接页或地址簿连接。",
            ["DropFilesHint"] = "将文件拖放到远程屏幕即可立即上传",
            ["LocalFiles"] = "本地计算机",
            ["RemoteFiles"] = "远程计算机",
            ["UpFolder"] = "上级",
            ["Refresh"] = "刷新",
            ["Upload"] = "上传",
            ["Download"] = "下载",
            ["NewFolder"] = "新建文件夹",
            ["Delete"] = "删除",
            ["FileReady"] = "文件传输就绪 (支持拖放)",
            ["FileUploading"] = "正在上传",
            ["FileDownloading"] = "正在下载",
            ["FileError"] = "错误",
            ["ColName"] = "名称",
            ["ColSize"] = "大小",
            ["ColModified"] = "修改时间",
            ["ColType"] = "类型",
            ["ColAlias"] = "设备名称",
            ["ColStormId"] = "STORM ID",
            ["ColHost"] = "主机 / IP地址",
            ["ColGroup"] = "分组",
            ["ColMac"] = "MAC地址 (WOL)",
            ["ColAuth"] = "访问方式",
            ["ColActions"] = "操作",
            ["AuthSavedPwd"] = "已存密码",
            ["AuthPinOnly"] = "PIN / 确认",
            ["DefaultGroup"] = "工作站",
            ["DefaultDeviceName"] = "远程电脑",
            ["AddDevice"] = "添加设备",
            ["WakeOnLan"] = "唤醒",
            ["DeleteBtn"] = "删除",
            ["HintAlias"] = "设备别名",
            ["HintStormId"] = "STORM ID (9 位数字)",
            ["HintHost"] = "主机 / IP / SC1 邀请码",
            ["HintMac"] = "MAC 地址 (XX:XX:XX:XX:XX:XX)",
            ["HintGroup"] = "分组",
            ["AddDevicePwdLabel"] = "固定访问密码 (可选，免 PIN 自动登录)",
            ["RelayServerUrl"] = "STORM CONNECT 中继地址 (WSS)",
            ["DirectTcpPort"] = "直连 LAN / TCP 端口",
            ["EnableRelay"] = "启用云端中继备用",
            ["SaveNetworkBtn"] = "保存网络设置",
            ["EmbeddedRelay"] = "在此电脑运行内置团队中继节点",
            ["StartHub"] = "启动本地节点",
            ["StopHub"] = "停止本地节点",
            ["HubStopped"] = "已停止",
            ["HubListening"] = "监听于",
            ["DeployNote"] = "使用 deploy/ 文件夹 (Docker / systemd / Nginx) 部署私有中继服务。",
            ["UnattendedPwd"] = "无人值守访问密码",
            ["SavePassword"] = "保存密码",
            ["ClearPassword"] = "清除",
            ["PermControl"] = "允许鼠标和键盘控制",
            ["PermClipboard"] = "允许双向剪贴板同步",
            ["PermFiles"] = "允许文件传输",
            ["PermAudio"] = "允许音频传输",
            ["PermSystem"] = "允许系统操作 (锁屏 / 任务管理器)",
            ["UiScale"] = "界面缩放",
            ["AuditLogTitle"] = "安全与连接日志",
            ["ColTime"] = "日期和时间",
            ["ColPeer"] = "设备",
            ["ColMode"] = "通道",
            ["ColEvent"] = "事件",
            ["AuditOutgoingConnected"] = "已建立传出连接",
            ["AuditIncomingConnected"] = "已接受传入连接",
            ["ModeLanDirect"] = "局域网直连",
            ["ModeDirectIp"] = "直连 IP",
            ["ModeWssRelay"] = "WSS 中继",
            ["ModeP2pUdp"] = "P2P 直连",
            ["CheckUpdates"] = "检查更新",
            ["About"] = "关于",
            ["TipLang"] = "界面语言 (所有菜单、表格与提示)",
            ["TipTheme"] = "动态切换颜色主题",
            ["TipAccent"] = "动态切换强调色",
            ["TipFont"] = "动态切换界面字体",
            ["TipUpdates"] = "检查 STORM 门户与 GitHub 更新",
            ["TipAbout"] = "关于 STORM CONNECT",
            ["ConsentTitle"] = "传入连接请求",
            ["ConsentPermControl"] = "允许鼠标与键盘",
            ["ConsentPermClipboard"] = "允许剪贴板同步",
            ["ConsentPermFiles"] = "允许文件传输",
            ["ConsentPermAudio"] = "允许音频",
            ["AcceptFull"] = "允许完全控制",
            ["AcceptView"] = "仅查看",
            ["Decline"] = "拒绝",
            ["AuthPromptTitle"] = "远程身份验证",
            ["AuthPromptMsg"] = "请输入 PIN 或固定密码 (留空以请求对方手动批准):",
            ["RememberConnectionChk"] = "保存连接和密码 (下次免 PIN 登录)",
            ["RememberAliasHint"] = "连接名称 (地址簿)",
            ["Ok"] = "确定",
            ["Cancel"] = "取消",
            ["Close"] = "关闭",
            ["UpdateAvailableTitle"] = "发现新版本",
            ["UpdateBtn"] = "更新",
            ["LaterBtn"] = "稍后",
            ["UpToDateMsg"] = "您已安装最新版本",
            ["UpdateNewAvailable"] = "有新版本可用。",
            ["AboutDesc"] = "面向 STORM 生态的高速远程桌面、多显示器 DXGI 采集、文件管理器、音频、剪贴板同步、Wake-on-LAN 与无服务器直连工具。",
            ["TrayRestore"] = "打开 STORM CONNECT",
            ["TrayAbout"] = "关于",
            ["TrayExit"] = "退出",
            ["AutoOsLang"] = "系统 (自动)",
            ["NavGuide"] = "使用指南",
            ["TipToggleSidebar"] = "折叠/展开侧栏",
            ["SasFingerprintLabel"] = "安全码 (SAS)",
            ["SubTabAppearance"] = "外观",
            ["SubTabSecurity"] = "安全",
            ["SubTabAbout"] = "关于",
            ["AboutKpiVersion"] = "版本",
            ["AboutKpiPlatform"] = "平台",
            ["AboutKpiProtocol"] = "协议",
            ["AboutKpiMode"] = "模式",
            ["AboutKpiEngine"] = "引擎",
            ["AboutKpiAccess"] = "权限",
            ["AboutModeInstalled"] = "已安装",
            ["AboutModePortable"] = "便携版",
            ["AboutAccessAdmin"] = "管理员",
            ["AboutAccessUser"] = "普通用户",
            ["AboutAckTitle"] = "致谢与生态系统",
            ["AboutAckBody"] = "基于 .NET 10、WPF、DXGI、ECDH P-256、AES-256-GCM、WSS Relay 与 STORM HYPER VELVET 设计系统构建。",
            ["GuideTitle"] = "快速使用指南",
            ["GuideQuickTitle"] = "1. 快速连接",
            ["GuideQuickBody"] = "输入 9 位 STORM ID、IP:Port、[IPv6]:Port 或 SC1-... 邀请码。局域网设备会自动显示。",
            ["GuideAuthTitle"] = "2. 安全与 SAS 校验码",
            ["GuideAuthBody"] = "每个会话均使用 ECDH P-256 + HKDF-SHA256 + AES-256-GCM 加密。请核对两端屏幕上的 SAS 校验码。",
            ["GuideFilesTitle"] = "3. 文件管理器与拖放",
            ["GuideFilesBody"] = "使用双栏管理器或直接将文件拖放至远程屏幕，支持 256 KB 分块与 SHA-256 校验。",
            ["GuideRelayTitle"] = "4. 内置中心与自建中继",
            ["GuideRelayBody"] = "可一键启动本地中继中心，或使用 deploy/ 目录通过 Docker / systemd / Nginx 自建 TLS 中继。",
            ["GuideAndroidTitle"] = "5. Android 客户端",
            ["GuideAndroidBody"] = "支持捏合缩放、显示器切换、文件下载和内置自动更新。",
            ["FooterReady"] = "就绪",
            ["AppearanceNote"] = "使用顶部选择器实时切换语言 (16 + 自动)、主题 (9)、强调色 (13) 和字体 (11)。",
            ["SubTabSystem"] = "系统",
            ["SubTabBackup"] = "备份与恢复",
            ["AppearancePreviewTitle"] = "实时外观预览",
            ["AppearancePreviewHint"] = "精细 1px 倒角边框、粗体字段标签、和谐按钮配色与多色图标。",
            ["PreviewPrimaryBtn"] = "主要操作",
            ["PreviewEmeraldBtn"] = "确认",
            ["PreviewAmberBtn"] = "提示",
            ["PreviewDangerBtn"] = "断开连接",
            ["ScaleAuto"] = "自动 (100%)",
            ["ReducedMotionLabel"] = "减弱动态效果 (关闭动画)",
            ["SystemGeneralTitle"] = "STORM 生态通用设置",
            ["SystemAppTitle"] = "STORM CONNECT 安全与访问",
            ["CloseToTrayLabel"] = "关闭窗口 [X] 时最小化到系统托盘",
            ["StartMinimizedLabel"] = "启动时最小化到系统托盘",
            ["SyncEcoProfileLabel"] = "与 STORM 生态同步主题、强调色、字体、语言和缩放比例",
            ["AutoUpdateIntervalLabel"] = "自动检查更新间隔 (小时)",
            ["OpenDataFolderBtn"] = "打开数据文件夹",
            ["BackupOverviewTitle"] = "配置备份与恢复",
            ["BackupOverviewDesc"] = "以 JSON 格式导出或导入 STORM CONNECT 设置。绑定本机的密码与密钥将自动排除。",
            ["BackupLayersTitle"] = "包含的数据内容",
            ["BackupIncludeBook"] = "地址簿条目 (不含已保存密码)",
            ["BackupIncludeAudit"] = "会话审计日志历史",
            ["BackupExportBtn"] = "导出备份 JSON",
            ["BackupImportBtn"] = "导入备份 JSON",
            ["BackupSyncEcoNowBtn"] = "同步 STORM 生态配置",
            ["BackupExportedOk"] = "备份已成功导出。",
            ["BackupImportedOk"] = "备份已导入并应用。",
            ["BackupImportFailed"] = "导入备份文件失败。",
            ["EcoProfileSyncedOk"] = "已与 STORM 生态配置文件同步。",
            ["GuideSearchPlaceholder"] = "搜索使用指南...",
            ["GuideNoMatches"] = "未找到匹配的指南内容。",
            ["DeleteLabel"] = "删除",
            ["SendLabel"] = "发送",
            ["FooterCenterReady"] = "E2EE 通道就绪",
        };

        return new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["de"] = l_de,
            ["en"] = l_en,
            ["es"] = l_es,
            ["fr"] = l_fr,
            ["it"] = l_it,
            ["pt-BR"] = l_pt_BR,
            ["vi"] = l_vi,
            ["be"] = l_be,
            ["ru"] = l_ru,
            ["uk"] = l_uk,
            ["ur"] = l_ur,
            ["ar"] = l_ar,
            ["hi"] = l_hi,
            ["bn"] = l_bn,
            ["ja"] = l_ja,
            ["zh"] = l_zh,
        };
    }
}
