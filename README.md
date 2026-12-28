<p align="center">
  <img src="Assets/app_icon.png" alt="STORM CONNECT" width="128" height="128"/>
</p>

<h1 align="center">STORM CONNECT</h1>

<p align="center">
  <img src="https://img.shields.io/badge/Rust-Pure_Rust_Core_%2B_Desktop-f97316?style=for-the-badge&logo=rust&logoColor=white" alt="Pure Rust Core + Desktop"/>
  <img src="https://img.shields.io/badge/Android-Rust_JNI_%2B_APK-10b981?style=for-the-badge&logo=android&logoColor=white" alt="Android Rust JNI + APK"/>
  <img src="https://img.shields.io/badge/E2EE-ECDH_P--256_%2B_AES--256--GCM-06b6d4?style=for-the-badge" alt="E2EE ECDH P-256 + AES-256-GCM"/>
  <img src="https://img.shields.io/badge/Capture-DXGI_%2B_64x64_Delta-3b82f6?style=for-the-badge" alt="Capture DXGI + 64x64 Delta"/>
  <img src="https://img.shields.io/badge/Network-Direct_%2B_WSS_Mesh_%2B_Relay-6366f1?style=for-the-badge" alt="Network Direct + WSS Mesh + Relay"/>
  <img src="https://img.shields.io/badge/UI-16_Langs_%2B_RTL-ec4899?style=for-the-badge" alt="UI 16 Langs + RTL"/>
  <img src="https://img.shields.io/badge/Design-STORM_HYPER_VELVET-a855f7?style=for-the-badge" alt="Design STORM HYPER VELVET"/>
</p>

## Описание

**STORM CONNECT** - высокоскоростная система удаленного рабочего стола, многомониторного управления, сквозной передачи файлов, аудиостриминга и защищенной ретрансляции трафика для Windows и Android в экосистеме STORM. Приложение сочетает нативный захват экрана DXGI Desktop Duplication с потайловым `64x64` delta-сжатием, криптографическую защиту всех каналов связи по схеме ECDH P-256 + HKDF-SHA256 + AES-256-GCM с проверкой кода безопасности SAS (`XXXX-XXXX-XXXX`), умную маршрутизацию от прямых LAN/VPN-туннелей до бессерверной сети MQTT-over-WSS и собственного WSS-ретранслятора `storm-connect-relay`, а также унифицированный интерфейс `STORM HYPER VELVET` с поддержкой 16 языков (включая RTL), 9 тем и нативного Android-клиента.


<details>
<summary><strong>Скриншоты интерфейса</strong></summary>

<p align="center">
  <img src="assets/screenshots/01_ui.png" alt="Главное окно удаленного доступа STORM CONNECT" width="900"/>
</p>
<p align="center">
  <img src="assets/screenshots/02_ui.png" alt="Рабочее пространство и панель подключений STORM CONNECT" width="900"/>
</p>
<p align="center">
  <img src="assets/screenshots/03_ui.png" alt="Адаптивный интерфейс STORM HYPER VELVET в STORM CONNECT" width="900"/>
</p>

</details>

## Происхождение и форки

**STORM CONNECT** создан как независимый высокопроизводительный комплекс удаленного доступа и управления рабочим столом для экосистемы STORM на базе открытых криптографических и сетевых протоколов без привязки к сторонним облачным сервисам. Проект объединяет нативный десктопный клиент и хост на чистом Rust (`tao` + `wry` WebView2), мобильный клиент Android на едином Rust-ядре через JNI (`libstorm_connect_core.so`) и собственный сервер ретрансляции `storm-connect-relay` в едином визуальном стандарте `STORM HYPER VELVET`.

## Описание технологического стека

- **Ядро и десктопный клиент**: Чистый Rust (`storm-connect-protocol`, `storm-connect-core`, `storm-connect-desktop`), `tao` + `wry` WebView2, Native DXGI Desktop Duplication + GDI fallback, потайловое (`64x64`) delta-кодирование на `rayon` и билинейное масштабирование.
- **Мобильный клиент**: Единое чистое Rust-ядро `libstorm_connect_core.so` (JNI под `arm64-v8a`, `armeabi-v7a`, `x86_64`), облегченная оболочка Kotlin (`MainActivity`, `StormBackgroundService`), GPU-поток 60 FPS и интеграция Samsung Game Booster.
- **Криптография и защита**: ECDH P-256, HKDF-SHA256, AES-256-GCM, проверочный код SAS (`XXXX-XXXX-XXXX`), PBKDF2-SHA256, SHA-256, проверка заголовка `PE (MZ)` и подписи Authenticode (`WinVerifyTrust`).
- **Сеть и ретрансляция**: LAN UDP Discovery, IPv4/IPv6 Dual-Stack, UPnP IGD, NAT-PMP, STUN, VPN (Tailscale, ZeroTier, Radmin, WireGuard), MQTT-over-WSS (`Public Serverless Mesh`) и `storm-connect-relay` (WebSocket + UDP-сигнализация).
- **Интерфейс и локализация**: Дизайн-система `STORM HYPER VELVET`, 9 тем, 13 акцентов, 11 шрифтов (`Century Gothic` + встроенные TTF), 16 языков с RTL, JSON-профиль `%AppData%\STORM\ecosystem_profile.json` и резервное копирование.
- **Сборка и деплой**: `STORM CONNECT.sln`, скрипты `build_all.ps1` (`.ps1`, `.bat`, `.py`), Docker Compose и Nginx (`deploy/nginx-storm-connect-relay.conf`).

## Ключевые возможности

- **Многомониторный захват DXGI и Delta-кодирование**: Захват через Native DXGI Desktop Duplication с переключением между отдельными мониторами и режимом «Все мониторы», потайловым (`64x64`) delta-сжатием, билинейным масштабированием и безопасным ограничением потоков ЦП.
- **Сквозное шифрование (E2EE) и код безопасности SAS**: Обмен ключами ECDH P-256, вывод сессионных ключей через HKDF-SHA256, потоковое шифрование AES-256-GCM на всех каналах связи (LAN Direct, Direct IP, WSS Relay, WSS Mesh), защита от decompression-бомб и симметричный проверочный код SAS (`XXXX-XXXX-XXXX`).
- **Умный выбор маршрута и подключение без сервера**: Автообнаружение по LAN UDP Discovery, прямые подключения по LAN, VPN (Tailscale, ZeroTier, Radmin, WireGuard), IPv4 и IPv6 Dual-Stack, автоматический проброс портов UPnP IGD и NAT-PMP, STUN, одноразовый код приглашения `SC1-...` и бессерверная сеть MQTT-over-WSS (`Public Serverless Mesh`) по 9-значному STORM ID через публичные TLS-брокеры.
- **Собственный WSS-ретранслятор StormConnect.Relay**: Сервер ретрансляции с нулевым знанием содержимого (`7443/tcp` для WebSocket `/connect-relay`, `/ws`, `/session/{token}`, `/health` и `7444/udp` для UDP-сигнализации), защитой владения STORM ID (`OwnerToken`), лимитами частоты подключений, очисткой устаревших сессий, конфигами Docker Compose / Nginx и встроенным режимом локального командного узла в один клик.
- **Полный контроль ввода и быстрые команды**: Передача координат мыши по всему виртуальному рабочему столу, прокрутка, сочетания клавиш, ввод Unicode-символов, автосброс зажатых клавиш при потере фокуса, быстрые действия (`Диспетчер задач`, `Блокировка ПК`, `Win+R`, `Alt+Tab`, снимок экрана) и встроенная вкладка «Инструкция» с живым поиском.
- **Двусторонний буфер обмена и передача аудио**: Мгновенная синхронизация текста и изображений с защитой от эха, а также потоковая передача звука удаленного рабочего стола.
- **Двухпанельный файловый менеджер и Drag-and-Drop**: Просмотр дисков и папок удаленного ПК, потоковая загрузка и скачивание блоками по 256 КБ с защитой от обхода каталогов (path traversal) и проверкой целостности SHA-256, плюс перетаскивание файлов прямо в окно удаленного экрана.
- **Адресная книга, Wake-on-LAN и гибкая безопасность**: Группировка устройств, пробуждение ПК по локальной сети (Magic Packet), одноразовый PIN с защитой от перебора, пароль постоянного доступа на базе PBKDF2-SHA256 без хранения открытого пароля, интерактивное окно подтверждения прав и журнал аудита сессий.
- **Единый интерфейс STORM HYPER VELVET**: Компактная сетка `HYPER COMPACT PRO`, выделение `VELVET NEUMORPH`, тонкая `1px` видимая огранка полей без засветов, жирные подписи полей и столбцов, кнопки с контрастом WCAG AA >= 4.5:1 (`#FFFFFF`), векторные иконки с палитрами для темных тем и светлой `DAY`, 9 тем, 13 акцентов, 11 шрифтов (`Century Gothic` по умолчанию), 16 языков (включая RTL), 4 канонические вкладки настроек, синхронизация `%AppData%\STORM\ecosystem_profile.json`, Single-Instance, трей по `[X]`, память геометрии окна и Windows 11 Snap Layouts.
- **Нативный клиент Android и автообновление**: Клиент Android на едином Rust-ядре (`libstorm_connect_core.so`) в стиле `STORM HYPER VELVET` с матричным масштабированием щипком и панорамированием, прокруткой двумя пальцами, правым кликом долгим нажатием, экранной и аппаратной клавиатурой, JSON-бэкапом, No-SAF-устойчивым файловым браузером, оптимизацией под малый объем ОЗУ, сохранением в `/storage/emulated/0/STORM CONNECT/downloads`, интеграцией с Samsung Game Booster и автообновлением APK, а на Windows - проверкой HTTPS, заголовка `PE (MZ)`, SHA-256 и подписи Authenticode (`WinVerifyTrust`).

## Поддерживаемые платформы и форматы

- **Windows (`x64` / Desktop)**: Нативное приложение на чистом Rust (`STORM CONNECT.exe`) с DXGI-захватом нескольких мониторов, контролем ввода, буфером обмена, аудиостримингом, файловым менеджером, Wake-on-LAN, единым темным установщиком (`Setup.exe` / `Uninstall.exe`), портативным режимом (`Portable.zip`), режимом единственного экземпляра, треем по `[X]`, памятью геометрии окна и Windows 11 Snap Layouts.
- **Android (`APK` / Rust JNI + Kotlin)**: Мобильный клиент на едином Rust-ядре (`libstorm_connect_core.so`) и JNI-оболочке Kotlin в стиле `STORM HYPER VELVET` с матричным масштабированием щипком и панорамированием, прокруткой двумя пальцами, долгим нажатием для правого клика, экранной и аппаратной клавиатурой, JSON-бэкапом, No-SAF-устойчивым файловым браузером, оптимизацией под устройства с малым объемом ОЗУ, каталогом `/storage/emulated/0/STORM CONNECT/downloads`, поддержкой Samsung Game Booster и автообновлением APK.
- **Linux / Docker (`storm-connect-relay`)**: Легковесный сервер ретрансляции и UDP-сигнализации (`7443/tcp` и `7444/udp`) с нулевым знанием содержимого, поддержкой Docker Compose, systemd и обратного прокси Nginx TLS (`/connect-relay`, `/ws`, `/session/{token}`, `/health`).

## Установка и запуск

- **Установщик Windows (`*_Setup.exe`)**: Скачайте и запустите `Setup.exe` для установки в `C:\Program Files\STORM CONNECT` или выбора портативного режима; установщик автоматически настраивает правила Брандмауэра Windows, ярлыки и полноценный деинсталлятор `Uninstall.exe`.
- **Портативный архив (`*.zip`)**: Распакуйте `Portable.zip` в любую удобную папку без установки в систему и запустите `STORM CONNECT.exe`.
- **Клиент для Android (`*.apk`)**: Установите пакет `.apk` на устройство Android; данные приложения и загрузки сохраняются в каталог `/storage/emulated/0/STORM CONNECT`.
- **Сервер ретрансляции (`storm-connect-relay`)**: Перейдите в каталог `deploy` и выполните `docker compose up -d --build` (порты `7443/tcp` и `7444/udp`), либо подключите конфигурацию `deploy/nginx-storm-connect-relay.conf` для работы за Nginx по `wss://<ваш-домен>/connect-relay`.
- **Сборка из исходников на Windows**: При наличии .NET SDK 10, JDK 21 и Android SDK запустите `.\build_all.ps1` в корне репозитория - готовые подписанные артефакты сохраняются в папку `Files/`.

## Благодарности

- **Программы и утилиты**: Встроенный сервер ретрансляции и UDP-сигнализации `storm-connect-relay`, единый темный установщик Windows с `Uninstall.exe` и скрипт полной сборки `build_all.ps1`.
- **Технологии и библиотеки**: C# / .NET Desktop, Native DXGI Desktop Duplication, Kotlin для Android, криптографический стек ECDH P-256, HKDF-SHA256, AES-256-GCM, PBKDF2-SHA256 и SHA-256.
- **Форматы и сервисы**: Сетевые протоколы LAN UDP Discovery, IPv4/IPv6 Dual-Stack, UPnP IGD, NAT-PMP, STUN, MQTT-over-WSS (`test.mosquitto.org`, `broker.hivemq.com`), WebSocket Relay, Docker Compose, Nginx и JSON-профили.
- **Дизайн-система и экосистема**: Унифицированный стандарт `STORM HYPER VELVET` (сетка `HYPER COMPACT PRO`, выделение `VELVET NEUMORPH`, 9 тем, 13 акцентов, 11 шрифтов с `Century Gothic`, 16 языков с RTL и синхронизация `%AppData%\STORM\ecosystem_profile.json`).

## Локализация и описание на 16 языках

<details>
<summary><strong>Deutsch</strong></summary>

<div>

**Hochgeschwindigkeits-System für Multi-Monitor-Remote-Desktop, E2EE-Dateitransfer, Audiostreaming und WSS-Relay für Windows und Android.**

- Multi-Monitor-Erfassung via Native DXGI Desktop Duplication mit 64x64-Delta-Kompression und CPU-Thread-Begrenzung.
- Ende-zu-Ende-Verschlüsselung mit ECDH P-256, HKDF-SHA256, AES-256-GCM und symmetrischem SAS-Sicherheitscode.
- Intelligentes Routing über LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, SC1-Einladungscodes, MQTT-over-WSS-Mesh und StormConnect.Relay.
- Zweispaltiger Dateimanager mit Drag-and-Drop und SHA-256-Prüfung, bidirektionale Zwischenablage, Audiostreaming und Wake-on-LAN.
- Einheitliche STORM HYPER VELVET Oberfläche in 16 Sprachen (inkl. RTL), 9 Themes und nativer Android-Client mit Pinch-to-Zoom.

Nutzen Sie Setup.exe oder Portable.zip unter Windows, installieren Sie die .apk auf Android und starten Sie StormConnect.Relay per Docker Compose.

</div>

</details>

<details>
<summary><strong>English</strong></summary>

<div>

**High-speed multi-monitor remote desktop, E2EE file transfer, audio streaming, and self-hosted WSS relay suite for Windows and Android.**

- Multi-monitor Native DXGI Desktop Duplication capture with 64x64 tile delta compression, bilinear scaling, and safe CPU thread throttling.
- End-to-end encryption using ECDH P-256, HKDF-SHA256, and AES-256-GCM across every channel with symmetric SAS fingerprints.
- Smart routing via LAN UDP discovery, VPNs, IPv4/IPv6 dual-stack, UPnP/NAT-PMP, STUN, SC1 invite codes, MQTT-over-WSS mesh, and self-hosted StormConnect.Relay.
- Dual-pane file manager with Drag-and-Drop and SHA-256 integrity checks, bidirectional clipboard sync, audio streaming, and Wake-on-LAN.
- Unified STORM HYPER VELVET UI with 16 languages (including RTL), 9 themes, Authenticode auto-updater, and a native Kotlin Android client.

Run Setup.exe or extract Portable.zip on Windows, install the .apk on Android, and deploy StormConnect.Relay with Docker Compose.

</div>

</details>

<details>
<summary><strong>Español</strong></summary>

<div>

**Sistema de escritorio remoto multimonitor de alta velocidad, transferencia de archivos cifrada y retransmision WSS para Windows y Android.**

- Captura multimonitor con Native DXGI Desktop Duplication, compresion delta por bloques de 64x64 y control seguro de hilos de CPU.
- Cifrado de extremo a extremo con ECDH P-256, HKDF-SHA256 y AES-256-GCM en todos los canales con codigo de seguridad SAS.
- Enrutamiento inteligente por LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, codigos SC1, red MQTT-over-WSS y servidor propio StormConnect.Relay.
- Gestor de archivos de doble panel con arrastrar y soltar y verificacion SHA-256, portapapeles bidireccional, audio en vivo y Wake-on-LAN.
- Interfaz STORM HYPER VELVET en 16 idiomas (con RTL), 9 temas, actualizador con firma Authenticode y cliente nativo Android.

Instale Setup.exe o extraiga Portable.zip en Windows, instale el paquete .apk en Android y despliegue StormConnect.Relay con Docker Compose.

</div>

</details>

<details>
<summary><strong>Français</strong></summary>

<div>

**Suite de bureau a distance multi-ecran haute vitesse, transfert de fichiers chiffre E2EE, streaming audio et relais WSS pour Windows et Android.**

- Capture multi-ecran via Native DXGI Desktop Duplication avec compression delta 64x64, mise a l'echelle bilineaire et limitation CPU.
- Chiffrement de bout en bout ECDH P-256, HKDF-SHA256 et AES-256-GCM sur tous les canaux avec code de verification SAS.
- Routage intelligent via LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, invitations SC1, maillage MQTT-over-WSS et relais StormConnect.Relay.
- Gestionnaire de fichiers double panneau avec glisser-deposer et controle SHA-256, presse-papiers bidirectionnel, flux audio et Wake-on-LAN.
- Interface STORM HYPER VELVET en 16 langues (dont RTL), 9 themes, mise a jour Authenticode et client Android natif avec zoom tactile.

Executez Setup.exe ou extrayez Portable.zip sous Windows, installez le fichier .apk sur Android et lancez StormConnect.Relay via Docker Compose.

</div>

</details>

<details>
<summary><strong>Italiano</strong></summary>

<div>

**Sistema desktop remoto multimonitor ad alta velocita, trasferimento file cifrato E2EE, streaming audio e relay WSS per Windows e Android.**

- Acquisizione multimonitor DXGI Desktop Duplication con compressione delta 64x64, scaling bilineare e controllo dei thread CPU.
- Crittografia end-to-end ECDH P-256, HKDF-SHA256 e AES-256-GCM su ogni canale con codice di verifica SAS simmetrico.
- Instradamento intelligente tramite LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, codici SC1, rete MQTT-over-WSS e StormConnect.Relay.
- File manager a doppio pannello con Drag-and-Drop e controllo SHA-256, appunti bidirezionali, streaming audio e Wake-on-LAN.
- Interfaccia STORM HYPER VELVET in 16 lingue (con RTL), 9 temi, aggiornamento Authenticode e client Android nativo.

Avvia Setup.exe o estrai Portable.zip su Windows, installa il file .apk su Android ed esegui StormConnect.Relay con Docker Compose.

</div>

</details>

<details>
<summary><strong>Português (Brasil)</strong></summary>

<div>

**Sistema de acesso remoto multimonitor de alta velocidade, transferencia de arquivos criptografada e relay WSS para Windows e Android.**

- Captura multimonitor via Native DXGI Desktop Duplication com compressao delta 64x64 e controle seguro de threads de CPU.
- Criptografia ponta a ponta com ECDH P-256, HKDF-SHA256 e AES-256-GCM em todos os canais com codigo simetrico SAS.
- Roteamento inteligente por LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, convites SC1, malha MQTT-over-WSS e StormConnect.Relay.
- Gerenciador de arquivos de dois paineis com arrastar e soltar e verificacao SHA-256, area de transferencia bidirecional, audio e Wake-on-LAN.
- Interface STORM HYPER VELVET em 16 idiomas (com RTL), 9 temas, atualizador Authenticode e cliente Android nativo.

Use o Setup.exe ou extraia o Portable.zip no Windows, instale o pacote .apk no Android e execute o StormConnect.Relay via Docker Compose.

</div>

</details>

<details>
<summary><strong>Tiếng Việt</strong></summary>

<div>

**He thong dieu khien may tinh tu xa da man hinh toc do cao, truyen tep ma hoa E2EE va chuyen tiep WSS cho Windows va Android.**

- Chup da man hinh DXGI Desktop Duplication voi nen delta 64x64 va gioi han luong CPU an toan.
- Ma hoa dau cuoi ECDH P-256, HKDF-SHA256 va AES-256-GCM tren moi kenh kem ma xac thuc SAS doi xung.
- Dinh tuyen thong minh qua LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, ma moi SC1, mang MQTT-over-WSS va may chu StormConnect.Relay.
- Trinh quan ly tep hai khung keo-tha kem kiem tra SHA-256, dong bo bang tam hai chieu, truyen am thanh va Wake-on-LAN.
- Giao dien STORM HYPER VELVET voi 16 ngon ngu (gom RTL), 9 chu de, cap nhat Authenticode va ung dung Android goc.

Chay Setup.exe hoac giai nen Portable.zip tren Windows, cai .apk tren Android va trien khai StormConnect.Relay bang Docker Compose.

</div>

</details>

<details>
<summary><strong>Беларуская</strong></summary>

<div>

**Высокахуткасная сістэма аддаленага працоўнага стала, шматманіторнага кіравання, E2EE-перадачы файлаў і WSS-рэтрансляцыі для Windows і Android.**

- Шматманіторны захоп DXGI Desktop Duplication з патайлавым delta-сцісканнем 64x64 і кантролем нагрузкі ЦП.
- Скразное шыфраванне ECDH P-256 + HKDF-SHA256 + AES-256-GCM з праверачным кодам SAS і абаронай PIN/PBKDF2-SHA256.
- Разумны выбар маршруту праз LAN Discovery, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, запрашэнні SC1, сетку MQTT-over-WSS і свой рэтранслятар StormConnect.Relay.
- Двухпанэльны файлавы менеджар з Drag-and-Drop і праверкай SHA-256, сінхранізацыя буфера абмену, перадача гуку і Wake-on-LAN.
- Інтэрфейс STORM HYPER VELVET на 16 мовах (з RTL), 9 тэм, сінхранізацыя профілю экасістэмы і натыўны кліент Android.

Усталюйце праз Setup.exe або распакуйце Portable.zip на Windows, усталюйце .apk на Android і падніміце StormConnect.Relay праз Docker Compose.

</div>

</details>

<details>
<summary><strong>Русский</strong></summary>

<div>

**Высокоскоростной удаленный рабочий стол с многомониторным управлением, шифрованной передачей файлов и WSS-ретрансляцией для Windows и Android.**

- Многомониторный захват DXGI Desktop Duplication с потайловым delta-сжатием 64x64 и контролем потоков ЦП.
- Сквозное шифрование ECDH P-256 + HKDF-SHA256 + AES-256-GCM с кодом проверки SAS и защитой PIN/PBKDF2-SHA256.
- Умная маршрутизация через LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, коды SC1, сеть MQTT-over-WSS и свой WSS-ретранслятор StormConnect.Relay.
- Двухпанельный файловый менеджер с Drag-and-Drop и проверкой SHA-256, двусторонний буфер обмена, передача звука и Wake-on-LAN.
- Единый интерфейс STORM HYPER VELVET на 16 языках (с RTL), 9 тем, автообновление с проверкой Authenticode и нативный клиент Android.

Установите Setup.exe или распакуйте Portable.zip на Windows, установите .apk на Android и разверните StormConnect.Relay через Docker Compose.

</div>

</details>

<details>
<summary><strong>Українська</strong></summary>

<div>

**Високошвидкісний віддалений робочий стіл, багатомоніторне керування, E2EE-передача файлів і WSS-ретрансляція для Windows та Android.**

- Багатомоніторне захоплення DXGI Desktop Duplication із потайловим delta-стисненням 64x64 та безпечним лімітом потоків ЦП.
- Наскрізне шифрування ECDH P-256 + HKDF-SHA256 + AES-256-GCM на всіх каналах із симетричним кодом перевірки SAS.
- Розумний вибір маршруту через LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, запрошення SC1, мережу MQTT-over-WSS та власний StormConnect.Relay.
- Двопанельний файловий менеджер з Drag-and-Drop та перевіркою SHA-256, двосторонній буфер обміну, передача звуку і Wake-on-LAN.
- Інтерфейс STORM HYPER VELVET із 16 мовами (включно з RTL), 9 тем, оновлення з підписом Authenticode та нативний Android-клієнт.

Встановіть Setup.exe або розпакуйте Portable.zip на Windows, інсталюйте .apk на Android і запустіть StormConnect.Relay через Docker Compose.

</div>

</details>

<details>
<summary><strong>اردو</strong></summary>

<div dir="rtl">

**Windows اور Android کے لیے تیز رفتار ملٹی مانیٹر ریموٹ ڈیسک ٹاپ، E2EE فائل ٹرانسفر اور WSS ریلے سسٹم۔**

- DXGI Desktop Duplication کے ذریعے ملٹی مانیٹر کیپچر، 64x64 ڈیلٹا کمپریشن اور محفوظ CPU تھریڈ کنٹرول۔
- تمام چینلز پر ECDH P-256، HKDF-SHA256 اور AES-256-GCM اینڈ ٹو اینڈ انکرپشن اور SAS تصدیقی کوڈ۔
- LAN UDP، VPN، IPv4/IPv6، UPnP/NAT-PMP، STUN، SC1 دعوتی کوڈ، MQTT-over-WSS اور StormConnect.Relay کے ذریعے ذہین روٹنگ۔
- ڈریگ اینڈ ڈراپ اور SHA-256 تصدیق کے ساتھ ڈوئل پین فائل مینیجر، دوطرفہ کلپ بورڈ، آڈیو اسٹریمنگ اور Wake-on-LAN۔
- 16 زبانوں (RTL سمیت) اور 9 تھیمز کے ساتھ STORM HYPER VELVET انٹرفیس اور پنچ زوم والا مقامی Android کلائنٹ۔

Windows پر Setup.exe یا Portable.zip استعمال کریں، Android پر .apk انسٹال کریں اور Docker Compose سے StormConnect.Relay چلائیں۔

</div>

</details>

<details>
<summary><strong>العربية</strong></summary>

<div dir="rtl">

**نظام تحكم عن بعد فائق السرعة متعدد الشاشات ونقل ملفات مشفر وموجه WSS لمنظومة STORM على Windows وAndroid.**

- التقاط متعدد الشاشات عبر DXGI Desktop Duplication مع ضغط دلتا بمربعات 64x64 وموازنة استخدام المعالج.
- تشفير طرفي شامل عبر ECDH P-256 وHKDF-SHA256 وAES-256-GCM مع رمز تحقق متماثل SAS.
- توجيه ذكي عبر LAN UDP وIPv4/IPv6 وVPN وUPnP/NAT-PMP وSTUN ورموز دعوة SC1 وشبكة MQTT-over-WSS وخادم StormConnect.Relay.
- مدير ملفات مزدوج اللوحات مع السحب والإفلات والتحقق عبر SHA-256 ومزامنة الحافظة وبث الصوت وWake-on-LAN.
- واجهة STORM HYPER VELVET بـ 16 لغة مع دعم RTL و9 سمات وتطبيق Android أصلي مع التكبير باللمس.

ثبت عبر ملف Setup.exe على Windows أو فك ضغط Portable.zip أو ثبت حزمة .apk على Android وشغل StormConnect.Relay عبر Docker Compose.

</div>

</details>

<details>
<summary><strong>हिन्दी</strong></summary>

<div>

**Windows और Android के लिए तेज मल्टी-मॉनिटर रिमोट डेस्कटॉप, E2EE फाइल ट्रांसफर, ऑडियो स्ट्रीमिंग और WSS रिले सिस्टम।**

- DXGI Desktop Duplication के साथ मल्टी-मॉनिटर कैप्चर, 64x64 डेल्टा कम्प्रेशन और सुरक्षित CPU थ्रेड नियंत्रण।
- सभी चैनलों पर ECDH P-256, HKDF-SHA256 और AES-256-GCM एंड-टू-एंड एन्क्रिप्शन तथा SAS सुरक्षा कोड।
- LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, SC1 इनवाइट कोड, MQTT-over-WSS और StormConnect.Relay के साथ स्मार्ट रूटिंग।
- ड्रैग-एंड-ड्रॉप और SHA-256 जांच के साथ डुअल-पेन फाइल मैनेजर, टू-वे क्लिपबोर्ड सिंक, ऑडियो स्ट्रीमिंग और Wake-on-LAN।
- 16 भाषाओं (RTL सहित) और 9 थीम वाला STORM HYPER VELVET UI तथा पिंच-जूम के साथ नेटिव Android क्लाइंट।

Windows पर Setup.exe या Portable.zip का उपयोग करें, Android पर .apk इंस्टॉल करें और Docker Compose से StormConnect.Relay चलाएं।

</div>

</details>

<details>
<summary><strong>বাংলা</strong></summary>

<div>

**STORM ইকোসিস্টেমের জন্য Windows এবং Android-এ উচ্চগতির মাল্টি-মনিটর রিমোট ডেস্কটপ, এনক্রিপ্টেড ফাইল ট্রান্সফার এবং WSS রিলে সিস্টেম।**

- DXGI Desktop Duplication মাল্টি-মনিটর ক্যাপচার, 64x64 ডেল্টা কম্প্রেশন এবং নিরাপদ সিপিইউ থ্রেড সীমাবদ্ধতা।
- ECDH P-256, HKDF-SHA256 এবং AES-256-GCM এন্ড-টু-এন্ড এনক্রিপশন ও SAS যাচাইকরণ কোড।
- LAN UDP, VPN, IPv4/IPv6, UPnP/NAT-PMP, STUN, SC1 আমন্ত্রণ কোড, MQTT-over-WSS এবং StormConnect.Relay সহ স্মার্ট রাউটিং।
- ড্র্যাগ-অ্যান্ড-ড্রপ ও SHA-256 যাচাইসহ ডুয়াল-প্যান ফাইল ম্যানেজার, ক্লিপবোর্ড সিঙ্ক, অডিও স্ট্রিমিং এবং Wake-on-LAN।
- 16টি ভাষা (RTL সহ), 9টি থিমযুক্ত STORM HYPER VELVET ইন্টারফেস এবং পিঞ্চ-জুমসহ নেটিভ Android ক্লায়েন্ট।

Windows-এ Setup.exe বা Portable.zip ব্যবহার করুন, Android-এ .apk ইনস্টল করুন এবং Docker Compose দিয়ে StormConnect.Relay চালান।

</div>

</details>

<details>
<summary><strong>日本語</strong></summary>

<div>

**Windows と Android 向けの高速マルチモニターリモートデスクトップ、E2EE ファイル転送、音声配信、WSS リレー統合システムです。**

- Native DXGI Desktop Duplication によるマルチモニター取得と 64x64 デルタ圧縮、安全な CPU スレッド制御に対応。
- ECDH P-256 と HKDF-SHA256 および AES-256-GCM のエンドツーエンド暗号化と対称 SAS セキュリティコードを採用。
- LAN UDP、VPN、IPv4/IPv6、UPnP/NAT-PMP、STUN、SC1 招待コード、MQTT-over-WSS、独自 StormConnect.Relay による最適経路選択。
- ドラッグ&ドロップと SHA-256 整合性検証付き 2 ペインファイルマネージャー、双方向クリップボード、音声転送、Wake-on-LAN を搭載。
- RTL を含む 16 言語と 9 テーマ対応の STORM HYPER VELVET UI およびピンチ操作対応のネイティブ Android クライアントを提供。

Windows では Setup.exe または Portable.zip を使用し、Android には .apk を導入し、StormConnect.Relay は Docker Compose で起動します。

</div>

</details>

<details>
<summary><strong>简体中文</strong></summary>

<div>

**面向 STORM 生态的高速多显示器远程桌面、端到端加密文件传输、音频串流与 WSS 中继系统, 支持 Windows 与 Android。**

- 基于 Native DXGI Desktop Duplication 的多显示器采集, 支持 64x64 分块增量压缩与安全的 CPU 线程限制。
- 全通道采用 ECDH P-256、HKDF-SHA256 与 AES-256-GCM 端到端加密, 并提供对称 SAS 安全校验码。
- 支持 LAN UDP 发现、VPN、IPv4/IPv6、UPnP/NAT-PMP、STUN、SC1 邀请码、MQTT-over-WSS 网络及自建 StormConnect.Relay 智能路由。
- 配备支持拖拽与 SHA-256 校验的双栏文件管理器、双向剪贴板同步、音频流传输及 Wake-on-LAN 唤醒。
- 内置 16 种语言(含 RTL)与 9 套主题的 STORM HYPER VELVET 界面, 并提供支持双指缩放的原生 Android 客户端。

在 Windows 上运行 Setup.exe 或解压 Portable.zip, 在 Android 上安装 .apk, 并可通过 Docker Compose 部署 StormConnect.Relay。

</div>

</details>
