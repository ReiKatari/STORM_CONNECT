// STORM CONNECT 2.0.0 - Searchable Guide (RU + EN + 16-lang fallback, strictly ASCII hyphen)
(function () {
  const TOPICS_RU = [
    {
      id: "quickstart",
      tag: "Начало работы",
      title: "Быстрое подключение за 10 секунд",
      body: "На компьютере-хосте откройте вкладку Подключение и передайте свой 9-значный Storm ID и временный 6-значный PIN (или код приглашения SC1). На клиенте Windows или Android введите Storm ID и нажмите Подключиться. Вы можете выбрать прямой LAN/IP, защищенный Relay или автономный Serverless MQTT-WSS Mesh без настройки роутера."
    },
    {
      id: "security",
      tag: "Безопасность",
      title: "Сквозное шифрование E2EE, SAS и Zero-Knowledge Relay",
      body: "Каждая сессия защищена эфемерным обменом ключами ECDH P-256, выводом направленных ключей HKDF-SHA256 и шифрованием AES-256-GCM с защитой от повтора пакетов (скользящее окно 64). Сверьте 12-символьный код SAS (XXXX-XXXX-XXXX) на обоих устройствах. Relay и Mesh видят только зашифрованный поток и не имеют доступа к экрану, вводу или файлам."
    },
    {
      id: "unattended",
      tag: "Доступ 24/7",
      title: "Неконтролируемый доступ и защита паролей DPAPI",
      body: "В Настройках -> Система включите Неконтролируемый доступ и задайте мастер-пароль. Хранится только PBKDF2-HMAC-SHA256 хэш (100 000 итераций), а сохраненные пароли в Адресной книге на Windows шифруются средствами Windows DPAPI. При экспорте резервной копии все секреты автоматически исключаются."
    },
    {
      id: "viewer",
      tag: "Экран и ввод",
      title: "60 FPS тайловый поток, мониторы и системные команды",
      body: "Хост на чистом Rust захватывает экран через DirectX DXGI Desktop Duplication (с автоматическим откатом на GDI при UAC/блокировке), вычисляет измененные тайлы 64x64 и отправляет JPEG-дельты. В окне сессии доступны переключение мониторов, масштабирование 1:1 / По размеру / Зум, системные действия (Блокировка, Диспетчер задач, Выполнить, Alt+Tab, Перенос окна) и чат."
    },
    {
      id: "files",
      tag: "Файлы и DnD",
      title: "Двухпанельный файловый менеджер и Drag-and-Drop",
      body: "Во вкладке Файлы открывайте локальные и удаленные папки одновременно. Перетащите любые файлы прямо из Проводника Windows в правую панель или зону загрузки - STORM CONNECT передаст их чанками по 256 КБ с потоковой проверкой SHA-256 и защитой от обхода путей."
    },
    {
      id: "network",
      tag: "Сеть и Relay",
      title: "Инвайт-код SC1, LAN-поиск, NAT-PMP, Wake-on-LAN и свой Relay",
      body: "Вкладка Сеть показывает локальный IP, STUN UDP-адрес, проброс порта NAT-PMP и генерирует инвайт-код SC1 для мгновенного прямого соединения. Также доступен встроенный Relay-хаб в один клик, автоматический поиск узлов в локальной сети (UDP 7445) и пробуждение ПК по Wake-on-LAN из Адресной книги."
    },
    {
      id: "android",
      tag: "Android + Rust",
      title: "Управление с Android (единое Rust-ядро через JNI)",
      body: "Мобильное приложение работает на том же чистом Rust-ядре (libstorm_connect_core.so) с идентичным дизайном STORM HYPER VELVET 2.0.0. Поддерживаются касание (ЛКМ), долгое нажатие (ПКМ), масштабирование двумя пальцами, прокрутка, экранная клавиатура, обмен буфером и фоновая служба удержания сессии."
    },
    {
      id: "ecosystem",
      tag: "Экосистема",
      title: "Единый дизайн STORM HYPER VELVET 2.0.0 и синхронизация",
      body: "9 тем оформления, 13 гармонизированных акцентов WCAG AA, 11 офлайн-шрифтов, цветные иконки Закона 61 и 16 языков (включая RTL). При включенной синхронизации настройки автоматически сохраняются в %AppData%\\STORM\\ecosystem_profile.json и подхватываются другими программами STORM."
    }
  ];

  const TOPICS_EN = [
    {
      id: "quickstart",
      tag: "Quick Start",
      title: "Connect in 10 seconds without router setup",
      body: "On the Windows host, open Connect and share your 9-digit Storm ID and 6-digit temporary PIN (or SC1 Invite Code). On Windows or Android client, enter the Storm ID and click Connect. Direct LAN/IP, encrypted Relay, and serverless MQTT-WSS Mesh fallback work seamlessly."
    },
    {
      id: "security",
      tag: "Security",
      title: "End-to-End ECDH P-256 + AES-256-GCM & Zero-Knowledge Relay",
      body: "Every session establishes ephemeral ECDH P-256 keys, HKDF-SHA256 directional keys, and AES-256-GCM with a 64-packet sliding replay window. Compare the symmetric SAS fingerprint (XXXX-XXXX-XXXX) on both screens. Relays and mesh brokers only ever see opaque encrypted frames."
    },
    {
      id: "unattended",
      tag: "24/7 Access",
      title: "Unattended password & Windows DPAPI vault",
      body: "In Settings -> System, enable Unattended Access and set a master password. Only a 100,000-iteration PBKDF2-HMAC-SHA256 hash is stored, and saved address-book passwords are encrypted with Windows DPAPI. Backup exports automatically strip all secrets."
    },
    {
      id: "viewer",
      tag: "Viewer & Input",
      title: "60 FPS tile-delta streaming, multi-monitor & system actions",
      body: "The pure-Rust host captures screens via DirectX DXGI Desktop Duplication (with automatic GDI fallback on UAC/Lock), hashes 64x64 tiles, and streams JPEG deltas directly to the GPU canvas. Switch monitors, adjust quality/zoom, run system actions (Lock, Task Manager, Run, Alt+Tab, Move Window) and chat live."
    },
    {
      id: "files",
      tag: "Files & DnD",
      title: "Dual-pane File Manager with live Drag-and-Drop",
      body: "Browse local and remote directories side by side. Drag files directly from Windows Explorer into the remote dropzone to upload in 256 KiB chunks with streaming SHA-256 verification and strict path-traversal protection."
    },
    {
      id: "network",
      tag: "Networking",
      title: "SC1 Invite Code, LAN Discovery, STUN/NAT-PMP, WoL & Embedded Relay",
      body: "Probe LAN/STUN/NAT-PMP endpoints, generate one-click SC1 Invite Codes, discover LAN peers on UDP 7445, wake sleeping PCs with Wake-on-LAN from Address Book, or toggle the built-in Rust Relay Hub."
    },
    {
      id: "android",
      tag: "Android + Rust",
      title: "Unified Rust JNI Core on Android",
      body: "Android runs the exact same pure-Rust engine (libstorm_connect_core.so) and STORM HYPER VELVET 2.0.0 interface with touch cursor, long-press right-click, pinch zoom, keyboard forwarding, clipboard sync, and foreground service persistence."
    },
    {
      id: "ecosystem",
      tag: "Ecosystem",
      title: "STORM HYPER VELVET 2.0.0 & cross-app profile sync",
      body: "9 themes, 13 WCAG AA jewel accents, 11 embedded offline fonts, Law 61 multi-color icons, and 16 languages with RTL. Changes sync non-destructively via %AppData%\\STORM\\ecosystem_profile.json across STORM apps."
    }
  ];

  window.StormGuide = {
    getTopics(lang) {
      const l = (window.StormI18n && window.StormI18n.resolveLang(lang)) || "en";
      return (l === "ru" || l === "be" || l === "uk") ? TOPICS_RU : TOPICS_EN;
    }
  };
})();
