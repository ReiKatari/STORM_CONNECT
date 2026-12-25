<p align="center">
  <img src="Assets/app_icon.png" alt="STORM CONNECT" width="144" height="144" />
</p>

<h1 align="center">STORM CONNECT</h1>

<p align="center">Высокоскоростная система удалённого рабочего стола, многомониторного управления, передачи файлов и защищённой ретрансляции трафика экосистемы <b>STORM</b>.</p>

## Ключевые возможности

- **Многомониторный захват DXGI + Delta-кодирование**: Захват экрана через Native DXGI Desktop Duplication с автоматическим переключением между отдельными мониторами и режимом «Все мониторы», плюс потайловое (`64x64`) delta-сжатие и билинейное масштабирование.
- **Сквозное шифрование (End-to-End) и код безопасности SAS**: Обмен ключами **ECDH P-256**, вывод сессионных ключей через **HKDF-SHA256**, потоковое шифрование **AES-256-GCM** на всех каналах связи (LAN Direct, Direct IP, WSS Relay, WSS Mesh) и симметричный проверочный код **SAS (`XXXX-XXXX-XXXX`)** на обоих устройствах.
- **Умный выбор маршрута и подключение без сервера**:
  - Автоматическое обнаружение устройств в локальной сети (**LAN Discovery** по UDP);
  - Прямое соединение по **LAN, VPN (Tailscale / ZeroTier / Radmin / WireGuard), IPv4 и IPv6 Dual-Stack**;
  - Автоматический проброс портов на роутере (**UPnP IGD** + **NAT-PMP**) и определение внешнего адреса через **STUN**;
  - Одноразовый **код приглашения `SC1-...`** - мгновенное подключение по прямому маршруту (LAN -> VPN -> IPv6 -> UPnP IPv4) без собственного сервера;
  - Встроенная **бессерверная сеть MQTT-over-WSS (`Public Serverless Mesh`)** с автоматическим выбором между публичными TLS-брокерами (`test.mosquitto.org`, `broker.hivemq.com`) для подключения по 9-значному **STORM ID** из любой точки мира;
  - Опциональный собственный **WSS-ретранслятор** с нулевым знанием содержимого (`StormConnect.Relay`), защитой владения `STORM ID` (`OwnerToken`), очисткой устаревших сессий и встроенным командным узлом.
- **Полный контроль ввода и системных команд**: Передача координат мыши по всему виртуальному рабочему столу, прокрутка, сочетания клавиш, быстрые действия (`Диспетчер задач`, `Блокировка ПК`, `Win+R`, `Alt+Tab`, снимок экрана) и встроенная вкладка **Инструкция**.
- **Двусторонний буфер обмена и передача аудио**: Мгновенная синхронизация текста и изображений с защитой от эха и потоковая передача звука.
- **Двухпанельный файловый менеджер + Drag-and-Drop**: Просмотр дисков и папок удалённого устройства, загрузка и скачивание файлов потоками по 256 КБ с проверкой SHA-256, а также перетаскивание файлов прямо на окно удалённого экрана.
- **Адресная книга и Wake-on-LAN**: Хранение устройств по группам, быстрый запуск сессии и пробуждение спящих ПК по локальной сети (Magic Packet).
- **Гибкая безопасность**: Одноразовый PIN-код, настраиваемый пароль постоянного неконтролируемого доступа (DPAPI + PBKDF2-SHA256), интерактивное окно подтверждения с выбором прав (управление, буфер обмена, файлы, звук) и журнал аудита сессий.
- **Единый интерфейс экосистемы STORM (`STORM AURORA FLUID`)**:
  - **16 языков (включая RTL для العربية и اردو)** с автоматическим определением языка ОС и мгновенным переключением;
  - **9 тем оформления** (`MIDNIGHT`, `NIGHT`, `DARK`, `DAY`, `FANTASY`, `CYBERPUNK`, `WARHAMMER 40K`, `ELEMENTAL`, `STORM`);
  - **13 цветов акцента** и **11 шрифтов** (включая встроенные TTF и `Century Gothic` по умолчанию) с динамическим переключением без перезапуска;
  - Сворачиваемая боковая панель, глобальный статус-футер, каноническая 3-блочная вкладка **О программе**, сворачивание в системный трей, автообновление с проверкой целостности `PE (MZ)` и единый тёмный установщик с полноценным `Uninstall.exe` и поддержкой портативного режима.
- **Нативный клиент Android (`APK`)**: Совместимый мобильный клиент с поддержкой 16 языков (RTL), 11 шрифтов, масштабированием щипком, переключением мониторов, точным отображением координат касаний, буфером обмена, операциями с файлами (No-SAF защита и встроенный файловый браузер), параллельной гонкой брокеров WSS Mesh, загрузками в `/storage/emulated/0/STORM CONNECT/downloads`, интеграцией с Samsung Game Booster и встроенным автообновлением APK.

---

## Развёртывание собственного сервера-ретранслятора (`StormConnect.Relay`)

Проект включает готовый легковесный сервер ретрансляции и UDP-сигнализации в каталоге `src/StormConnect.Relay` и конфигурации в `deploy/`.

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

**STORM CONNECT** is a high-performance multi-monitor remote desktop, encrypted file transfer, clipboard sync, audio streaming, Wake-on-LAN, and self-hosted WSS relay suite for Windows and Android within the STORM ecosystem. It uses clean-room open protocols (ECDH P-256 + HKDF-SHA256 + AES-256-GCM with symmetric SAS fingerprints), supports 16 languages (including RTL and OS auto-detection), 9 themes, 13 accents, 11 live fonts (`Century Gothic` default with embedded TTFs), a collapsible sidebar, built-in Guide, canonical 3-block About tab, close-to-tray behavior, PE-validated auto-updates, a full dark installer with `Uninstall.exe` and portable mode, an Android client with No-SAF resilience and APK auto-updating, and a deployable Docker/systemd/Nginx relay server with `STORM ID` ownership protection and expired session cleanup.
