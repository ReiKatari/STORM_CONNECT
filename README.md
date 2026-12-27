<p align="center">
  <img src="Assets/app_icon.png" alt="STORM CONNECT" width="144" height="144" />
</p>

<h1 align="center">STORM CONNECT</h1>

<p align="center">Высокоскоростная система удаленного рабочего стола, многомониторного управления, передачи файлов и защищенной ретрансляции трафика экосистемы <b>STORM</b>.</p>

## Ключевые возможности

- **Многомониторный захват DXGI + Delta-кодирование**: Захват экрана через Native DXGI Desktop Duplication с автоматическим переключением между отдельными мониторами и режимом «Все мониторы», потайловым (`64x64`) delta-сжатием, билинейным масштабированием и безопасным ограничением потоков ЦП.
- **Сквозное шифрование (End-to-End) и код безопасности SAS**: Обмен ключами **ECDH P-256**, вывод сессионных ключей через **HKDF-SHA256**, потоковое шифрование **AES-256-GCM** на всех каналах связи (LAN Direct, Direct IP, WSS Relay, WSS Mesh), защита от decompression-бомб и симметричный проверочный код **SAS (`XXXX-XXXX-XXXX`)** на обоих устройствах.
- **Умный выбор маршрута и подключение без сервера**:
  - Автоматическое обнаружение устройств в локальной сети (**LAN Discovery** по UDP);
  - Прямое соединение по **LAN, VPN (Tailscale / ZeroTier / Radmin / WireGuard), IPv4 и IPv6 Dual-Stack**;
  - Автоматический проброс портов на роутере (**UPnP IGD** + **NAT-PMP**) и определение внешнего адреса через **STUN**;
  - Одноразовый **код приглашения `SC1-...`** - мгновенное подключение по прямому маршруту (LAN -> VPN -> IPv6 -> UPnP IPv4) без собственного сервера;
  - Встроенная **бессерверная сеть MQTT-over-WSS (`Public Serverless Mesh`)** с параллельным подключением через публичные TLS-брокеры (`test.mosquitto.org`, `broker.hivemq.com`) для подключения по 9-значному **STORM ID** из любой точки мира;
  - Опциональный собственный **WSS-ретранслятор** с нулевым знанием содержимого (`StormConnect.Relay`), защитой владения `STORM ID` (`OwnerToken`), лимитами частоты подключений, фоновой очисткой устаревших сессий и встроенным командным узлом.
- **Полный контроль ввода и системных команд**: Передача координат мыши по всему виртуальному рабочему столу, прокрутка, сочетания клавиш, передача Unicode-символов, автоматический сброс зажатых клавиш при потере фокуса, быстрые действия (`Диспетчер задач`, `Блокировка ПК`, `Win+R`, `Alt+Tab`, снимок экрана) и встроенная вкладка **Инструкция** с живым поиском.
- **Двусторонний буфер обмена и передача аудио**: Мгновенная синхронизация текста и изображений с защитой от эха и потоковая передача звука.
- **Двухпанельный файловый менеджер + Drag-and-Drop**: Просмотр дисков и папок удаленного устройства, потоковая загрузка и скачивание по 256 КБ с защитой от обхода каталогов (path traversal) и сквозной проверкой целостности SHA-256, а также перетаскивание файлов прямо на окно удаленного экрана.
- **Адресная книга и Wake-on-LAN**: Хранение устройств по группам, быстрый запуск сессии и пробуждение спящих ПК по локальной сети (Magic Packet).
- **Гибкая безопасность**: Одноразовый PIN-код с защитой от перебора, пароль постоянного неконтролируемого доступа (PBKDF2-SHA256 без хранения открытого пароля на хосте), интерактивное окно подтверждения с выбором прав и журнал аудита сессий.
- **Единый интерфейс экосистемы STORM (`STORM HYPER VELVET`)**:
  - Компактная сетка `HYPER COMPACT PRO`, бархатное выделение `VELVET NEUMORPH`, тонкая `1px` видимая огранка полей без засветов, жирные названия полей и столбцов, гармоничные кнопки с белым текстом `#FFFFFF` (WCAG AA >= 4.5:1) и многоцветные векторные иконки Закона 61 (палитры для темных тем и светлой `DAY`);
  - **16 языков (включая RTL для العربية и اردو)** с автоматическим определением языка ОС и мгновенным переключением;
  - **9 тем оформления** (`MIDNIGHT`, `NIGHT`, `DARK`, `DAY`, `FANTASY`, `CYBERPUNK`, `WARHAMMER 40K`, `ELEMENTAL`, `STORM`), **13 цветов акцента** и **11 шрифтов** (`Century Gothic` по умолчанию + встроенные TTF);
  - 4 канонические вкладки настроек (**Оформление** с живым предпросмотром и выбором масштаба, **Система** с разделением на «Общее STORM» и «Уникальное STORM CONNECT», **Резервная копия** JSON и 3-блочная вкладка **О программе**);
  - Единая синхронизация профиля оформления экосистемы (`%AppData%\STORM\ecosystem_profile.json`), запуск в единственном экземпляре (Single-Instance), настраиваемое сворачивание в трей по `[X]`, память геометрии окна и поддержка Windows 11 Snap Layouts;
  - Автообновление с проверкой HTTPS-доменов, заголовка `PE (MZ)`, SHA-256 и подписи Authenticode, плюс единый темный установщик с полноценным `Uninstall.exe` и портативным режимом.
- **Нативный клиент Android (`APK`)**: Совместимый мобильный клиент в едином стиле `STORM HYPER VELVET` с поддержкой 16 языков (RTL), 9 тем, 13 акцентов, 11 шрифтов, матричного масштабирования щипком с панорамированием, прокрутки двумя пальцами, правого клика долгим нажатием, экранной и аппаратной клавиатуры, резервного копирования JSON, поиска по инструкции, операций с файлами (No-SAF защита и встроенный файловый браузер), адаптации под устройства с малым объемом ОЗУ, загрузок в `/storage/emulated/0/STORM CONNECT/downloads`, интеграции с Samsung Game Booster и встроенного автообновления APK.

---

## Развертывание собственного сервера-ретранслятора (`StormConnect.Relay`)

Проект включает легковесный сервер ретрансляции и UDP-сигнализации в каталоге `src/StormConnect.Relay` и конфигурации в `deploy/`.

### Запуск через Docker Compose

```bash
cd deploy
docker compose up -d --build
```

По умолчанию сервер слушает:
- `7443/tcp` - WebSocket-ретранслятор (`/connect-relay`, `/ws`, `/session/{token}`) и `/health`;
- `7444/udp` - служба UDP-сигнализации.

### Подключение за Nginx (TLS / порт 443)

Добавьте фрагмент из `deploy/nginx-storm-connect-relay.conf` в конфигурацию вашего домена и укажите адрес `wss://<ваш-домен>/connect-relay` на вкладке **Сеть и ретранслятор** в приложении. Также в приложении доступен встроенный режим локального командного узла в один клик.

---

## Установка и сборка из исходников

### Готовые релизы

- **Установщик Windows (`*_Setup.exe`)** - установка в `C:\Program Files\STORM CONNECT` или портативный режим, настройка правил Брандмауэра Windows, ярлыков и полноценного деинсталлятора `Uninstall.exe`;
- **Портативный архив (`*.zip`)** - распакуйте в любую папку и запустите `STORM CONNECT.exe`;
- **Android (`*.apk`)** - установите на устройство Android (данные и загрузки хранятся в `/storage/emulated/0/STORM CONNECT`).

### Сборка на Windows

Требуются .NET SDK 10, JDK 21 и Android SDK (для сборки APK):

```powershell
.\build_all.ps1
```

Готовые подписанные файлы сохраняются в папку `Files/`.

---

## English Summary

**STORM CONNECT** is a high-performance multi-monitor remote desktop, encrypted file transfer, clipboard sync, audio streaming, Wake-on-LAN, and self-hosted WSS relay suite for Windows and Android within the STORM ecosystem. It uses clean-room open protocols (ECDH P-256 + HKDF-SHA256 + AES-256-GCM with symmetric SAS fingerprints), implements the unified **STORM HYPER VELVET** design system (thin 1px faceted bevels, bold field labels, WCAG AA jewel buttons, Law 61 multi-color icons, 9 themes, 13 accents, 11 fonts, 16 languages with RTL and OS auto-detection, live appearance preview, 4 canonical Settings tabs, searchable Guide, and cross-app `ecosystem_profile.json` sync), enforces Single-Instance, configurable close-to-tray, window geometry memory, and Windows 11 Snap Layouts, includes an Authenticode-validated auto-updater and dark Windows installer with `Uninstall.exe` and portable mode, provides a hardened Android client with Matrix pan/zoom, soft/hardware keyboard forwarding, JSON backup, No-SAF resilience, and APK auto-updating, and ships a hardened Docker/systemd/Nginx relay server.
