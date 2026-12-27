package com.storm.connect.engine

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Paint
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import com.storm.connect.protocol.EncryptedTransportChannel
import com.storm.connect.protocol.MqttPipeTransportChannel
import com.storm.connect.protocol.MqttWssClient
import com.storm.connect.protocol.PacketType
import com.storm.connect.protocol.ProtocolConstants
import com.storm.connect.protocol.SconPacket
import com.storm.connect.protocol.StormCrypto
import com.storm.connect.protocol.TcpTransportChannel
import com.storm.connect.protocol.TransportChannel
import com.storm.connect.protocol.WsTransportChannel
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.URI
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.MessageDigest
import java.util.Base64
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap

data class DiscoveredLanDevice(
    val stormId: String,
    val hostName: String,
    val osName: String,
    val monitorCount: Int,
    val directPort: Int,
    val localIp: String,
    val lastSeenMs: Long
)

data class RemoteMonitor(
    val index: Int,
    val name: String,
    val width: Int,
    val height: Int,
    val isPrimary: Boolean
)

data class RemoteFileEntry(
    val name: String,
    val fullPath: String,
    val isDirectory: Boolean,
    val sizeBytes: Long
)

data class RemoteTelemetry(
    val mode: String = "Idle",
    val fps: Double = 0.0,
    val rttMs: Int = 0,
    val mbps: Double = 0.0,
    val width: Int = 0,
    val height: Int = 0,
    val sasFingerprint: String = ""
)

private data class ActiveDownload(
    val stream: FileOutputStream,
    val file: File,
    val totalBytes: Long,
    var receivedBytes: Long,
    val expectedSha256: String,
    val digest: MessageDigest
)

object PathUtils {
    fun sanitizeFileName(raw: String): String {
        val base = raw.replace('\\', '/').substringAfterLast('/').trim()
        val clean = base.replace(Regex("""[<>:"/\\|?*\u0000-\u001F]"""), "_")
        return if (clean.isBlank() || clean == "." || clean == "..") "download.bin" else clean
    }

    fun computeParentRemotePath(path: String): String {
        val trimmed = path.trim()
        if (trimmed.isEmpty() || trimmed == "/") return ""
        val isWin = trimmed.contains('\\') || Regex("^[A-Za-z]:").containsMatchIn(trimmed)
        if (isWin) {
            val clean = trimmed.trimEnd('\\')
            if (Regex("^[A-Za-z]:$").matches(clean)) return ""
            val idx = clean.lastIndexOf('\\')
            if (idx < 0) return ""
            val parent = clean.substring(0, idx)
            return if (Regex("^[A-Za-z]:$").matches(parent)) "$parent\\" else parent
        }
        val clean = trimmed.trimEnd('/')
        val idx = clean.lastIndexOf('/')
        return if (idx <= 0) "/" else clean.substring(0, idx)
    }

    fun joinRemotePath(dir: String, fileName: String): String {
        val cleanDir = dir.trim()
        if (cleanDir.isEmpty()) return fileName
        val isWin = cleanDir.contains('\\') || Regex("^[A-Za-z]:").containsMatchIn(cleanDir)
        return if (isWin) {
            if (cleanDir.endsWith("\\")) "$cleanDir$fileName" else "$cleanDir\\$fileName"
        } else {
            if (cleanDir.endsWith("/")) "$cleanDir$fileName" else "$cleanDir/$fileName"
        }
    }

    fun buildRelaySessionUrl(relayUrl: String, token: String): String {
        val uri = URI(relayUrl)
        val rawPath = uri.rawPath ?: ""
        val basePath = when {
            rawPath.endsWith("/connect-relay") -> rawPath.removeSuffix("/connect-relay")
            rawPath.endsWith("/ws") -> rawPath.removeSuffix("/ws")
            else -> rawPath.trimEnd('/')
        }
        return "${uri.scheme}://${uri.authority}$basePath/session/$token?role=initiator"
    }
}

class LanDiscoveryManager(private val selfStormId: String) {
    private val devices = ConcurrentHashMap<String, DiscoveredLanDevice>()
    private var job: Job? = null
    private var scope: CoroutineScope? = null

    fun start(onUpdated: (List<DiscoveredLanDevice>) -> Unit) {
        if (job != null) return
        val sc = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        scope = sc
        job = sc.launch {
            launch {
                var sock: DatagramSocket? = null
                try {
                    sock = DatagramSocket(ProtocolConstants.DEFAULT_LAN_PORT).apply {
                        reuseAddress = true
                        broadcast = true
                    }
                    val buf = ByteArray(4096)
                    while (isActive) {
                        val pkt = DatagramPacket(buf, buf.size)
                        sock.receive(pkt)
                        val json = JSONObject(String(pkt.data, 0, pkt.length, Charsets.UTF_8))
                        val id = json.optString("StormId").filter { it.isDigit() }
                        if (id.length == 9 && id != selfStormId) {
                            val ip = json.optString("LocalIp").ifBlank { pkt.address.hostAddress ?: "" }
                            devices[id] = DiscoveredLanDevice(
                                id,
                                json.optString("HostName", "PC"),
                                json.optString("OsName", "Windows"),
                                json.optInt("MonitorCount", 1),
                                json.optInt("DirectPort", ProtocolConstants.DEFAULT_DIRECT_PORT),
                                ip,
                                System.currentTimeMillis()
                            )
                            onUpdated(currentDevices())
                        }
                    }
                } catch (_: Exception) {
                } finally {
                    try { sock?.close() } catch (_: Exception) {}
                }
            }

            while (isActive) {
                try {
                    val now = System.currentTimeMillis()
                    var pruned = false
                    devices.entries.removeIf { (now - it.value.lastSeenMs > 15000).also { r -> if (r) pruned = true } }
                    if (pruned) onUpdated(currentDevices())

                    val beacon = JSONObject().apply {
                        put("StormId", selfStormId)
                        put("HostName", android.os.Build.MODEL)
                        put("OsName", "Android")
                        put("MonitorCount", 1)
                        put("DirectPort", ProtocolConstants.DEFAULT_DIRECT_PORT)
                        put("LocalIp", "")
                        put("TimestampUnixMs", now)
                    }.toString().toByteArray(Charsets.UTF_8)

                    DatagramSocket().use { bcast ->
                        bcast.broadcast = true
                        bcast.send(DatagramPacket(beacon, beacon.size, InetAddress.getByName("255.255.255.255"), ProtocolConstants.DEFAULT_LAN_PORT))
                    }
                } catch (_: Exception) {}
                delay(2800)
            }
        }
    }

    fun currentDevices(): List<DiscoveredLanDevice> {
        val now = System.currentTimeMillis()
        return devices.values.filter { now - it.lastSeenMs < 15000 }.sortedBy { it.hostName }
    }

    fun stop() {
        job?.cancel()
        scope?.cancel()
        job = null
        scope = null
    }
}

class RemoteSessionClient(
    private val localStormId: String,
    @Volatile var downloadsDir: File,
    private val lowRamMode: Boolean = false
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var connectJob: Job? = null
    private val connectLock = Any()
    private var channel: TransportChannel? = null
    private var compositeBitmap: Bitmap? = null
    private val bmpLock = Any()
    private val paint = Paint()

    private var framesCount = 0
    private var bytesCount = 0L
    private var lastWindowMs = System.currentTimeMillis()
    private var lastRttMs = 0
    private var audioTrack: AudioTrack? = null
    private var audioEnabled = true

    private val activeDownloads = ConcurrentHashMap<String, ActiveDownload>()

    var sessionFingerprint: String = ""
        private set

    var onStatus: ((String) -> Unit)? = null
    var onFrame: ((Bitmap) -> Unit)? = null
    var onMonitors: ((List<RemoteMonitor>) -> Unit)? = null
    var onTelemetry: ((RemoteTelemetry) -> Unit)? = null
    var onFileList: ((String, List<RemoteFileEntry>) -> Unit)? = null
    var onFileOpResult: ((Boolean, String) -> Unit)? = null
    var onTransferStatus: ((String) -> Unit)? = null
    var onClipboardText: ((String) -> Unit)? = null
    var onChat: ((String, String) -> Unit)? = null
    var onDisconnected: ((String) -> Unit)? = null

    val isConnected: Boolean get() = channel?.isConnected == true

    fun connect(
        targetInput: String,
        relayUrl: String,
        lanDevices: List<DiscoveredLanDevice>,
        promptSecret: suspend (String, String) -> String?
    ) {
        synchronized(connectLock) {
            connectJob?.cancel()
            disconnect()
            connectJob = scope.launch {
            var sessionClosed = false
            try {
                val trimmed = targetInput.trim()
                val digits = trimmed.filter { it.isDigit() }
                var preReadHostKey: SconPacket? = null
                val rawChannel: TransportChannel = when {
                    trimmed.startsWith("SC1-", ignoreCase = true) -> {
                        onStatus?.invoke("Connecting via Direct Invite Code...")
                        val (ch, key) = connectViaInviteCode(trimmed, relayUrl, lanDevices)
                        preReadHostKey = key
                        ch
                    }
                    digits.length != 9 || trimmed.contains('.') || trimmed.contains(':') -> {
                        onStatus?.invoke("Connecting Direct IP...")
                        val (host, port) = parseHostPort(trimmed, ProtocolConstants.DEFAULT_DIRECT_PORT)
                        TcpTransportChannel.connect(host, port, "DirectIp")
                    }
                    else -> {
                        val lan = lanDevices.firstOrNull { it.stormId == digits }
                        var tcp: TransportChannel? = null
                        if (lan != null) {
                            try {
                                onStatus?.invoke("Connecting LAN (${lan.localIp})...")
                                tcp = TcpTransportChannel.connect(lan.localIp, lan.directPort, "LanDirect")
                            } catch (_: Exception) {
                                tcp = null
                            }
                        }
                        if (tcp != null) tcp else {
                            val (ch, key) = connectViaRelay(digits, relayUrl)
                            preReadHostKey = key
                            ch
                        }
                    }
                }

                // ECDH P-256 + AES-256-GCM Handshake (Client = Initiator)
                val crypto = StormCrypto()
                val hostKeyPkt = preReadHostKey ?: rawChannel.receivePacket() ?: error("Host disconnected at KeyExchange")
                require(hostKeyPkt.type == PacketType.KeyExchange)
                rawChannel.sendPacket(PacketType.KeyExchange, crypto.localPublicKeyUncompressed)
                crypto.deriveKeys(hostKeyPkt.payload, isInitiator = true)
                sessionFingerprint = crypto.sessionFingerprint

                val enc = EncryptedTransportChannel(rawChannel, crypto)
                channel = enc

                val helloPkt = enc.receivePacket()
                val remoteName = if (helloPkt?.type == PacketType.Hello) {
                    JSONObject(String(helloPkt.payload, Charsets.UTF_8)).optString("HostName", trimmed)
                } else trimmed

                val chalPkt = enc.receivePacket() ?: error("Missing AuthChallenge")
                val chal = JSONObject(String(chalPkt.payload, Charsets.UTF_8))
                val salt = Base64.getDecoder().decode(chal.getString("Salt"))
                val nonce = Base64.getDecoder().decode(chal.getString("NonceChallenge"))
                val allowUnattended = chal.optBoolean("AllowUnattended", false)

                val secret = promptSecret(remoteName, sessionFingerprint)
                val mode = if (!secret.isNullOrBlank() && allowUnattended && secret.length > 6) 1 else 0
                val proof = if (!secret.isNullOrBlank()) StormCrypto.computeChallengeProof(secret, salt, nonce) else null

                val authReq = JSONObject().apply {
                    put("ClientStormId", localStormId)
                    put("ClientName", android.os.Build.MODEL)
                    put("Mode", mode)
                    if (proof != null) put("PinOrPasswordProof", proof)
                }.toString().toByteArray(Charsets.UTF_8)
                enc.sendPacket(PacketType.AuthRequest, authReq)

                while (true) {
                    val respPkt = enc.receivePacket() ?: error("Closed during auth")
                    if (respPkt.type != PacketType.AuthResponse) continue
                    val resp = JSONObject(String(respPkt.payload, Charsets.UTF_8))
                    if (resp.optBoolean("PendingConsent", false)) {
                        onStatus?.invoke("Waiting for host approval...")
                        continue
                    }
                    if (!resp.optBoolean("Accepted", false)) {
                        error(resp.optString("Reason", "Access denied"))
                    }
                    break
                }

                audioEnabled = enc.modeLabel != "WssMesh"
                if (audioEnabled) initAudioTrack()
                onStatus?.invoke("Connected: $remoteName | SAS: $sessionFingerprint")
                val pingJob = launch { pingLoop() }
                try {
                    receiveLoop(enc)
                } finally {
                    pingJob.cancel()
                }
                sessionClosed = true
            } catch (e: Exception) {
                if (!sessionClosed) {
                    onDisconnected?.invoke(e.message ?: "Connection failed")
                }
            } finally {
                disconnect()
            }
            }
        }
    }

    private fun parseHostPort(spec: String, defaultPort: Int): Pair<String, Int> {
        val s = spec.trim()
        if (s.startsWith("[")) {
            val end = s.indexOf(']')
            if (end > 0) {
                val host = s.substring(1, end)
                val port = if (end + 2 <= s.length && s[end + 1] == ':') s.substring(end + 2).toIntOrNull() ?: defaultPort else defaultPort
                return host to port
            }
        }
        val first = s.indexOf(':')
        val last = s.lastIndexOf(':')
        if (first == last && last > 0) {
            val p = s.substring(last + 1).toIntOrNull()
            if (p != null) return s.substring(0, last) to p
        }
        return s to defaultPort
    }

    private suspend fun connectViaInviteCode(
        code: String,
        relayUrl: String,
        lanDevices: List<DiscoveredLanDevice>
    ): Pair<TransportChannel, SconPacket?> {
        val b64 = code.substring(4).replace('-', '+').replace('_', '/')
        val padded = when (b64.length % 4) {
            2 -> "$b64=="
            3 -> "$b64="
            else -> b64
        }
        val json = JSONObject(String(Base64.getDecoder().decode(padded), Charsets.UTF_8))
        val stormId = json.optString("StormId", "").filter { it.isDigit() }
        val directPort = json.optInt("DirectPort", ProtocolConstants.DEFAULT_DIRECT_PORT)

        val candidates = mutableListOf<Triple<String, Int, String>>()
        lanDevices.firstOrNull { it.stormId == stormId }?.let {
            candidates.add(Triple(it.localIp, it.directPort, "LanDirect"))
        }
        json.optString("LanIp").takeIf { it.isNotBlank() }?.let { candidates.add(Triple(it, directPort, "LanDirect")) }
        json.optString("VpnIp").takeIf { it.isNotBlank() }?.let { candidates.add(Triple(it, directPort, "DirectIp")) }
        json.optString("GlobalIpv6").takeIf { it.isNotBlank() }?.let { candidates.add(Triple(it, directPort, "DirectIp")) }
        val pub4 = json.optString("PublicIpv4")
        val mappedPort = json.optInt("MappedTcpPort", 0)
        if (pub4.isNotBlank() && mappedPort > 0) {
            candidates.add(Triple(pub4, mappedPort, "DirectIp"))
        }

        for ((host, port, mode) in candidates.distinctBy { "${it.first}:${it.second}" }) {
            try {
                return TcpTransportChannel.connect(host, port, mode) to null
            } catch (_: Exception) {}
        }
        return connectViaRelay(stormId, relayUrl)
    }

    private suspend fun connectViaRelay(targetId: String, relayUrl: String): Pair<TransportChannel, SconPacket?> {
        if (relayUrl.isNotBlank()) {
            var ctrl: WsTransportChannel? = null
            var pipe: WsTransportChannel? = null
            var pipeOwned = false
            try {
                onStatus?.invoke("Connecting via STORM CONNECT Relay...")
                val c = WsTransportChannel(relayUrl, "WssRelay")
                ctrl = c
                if (withTimeoutOrNull(8_000) { c.awaitOpen() } == true) {
                    val conn = JSONObject().apply {
                        put("FromStormId", localStormId)
                        put("TargetStormId", targetId)
                    }.toString().toByteArray(Charsets.UTF_8)
                    c.sendPacket(PacketType.RelayConnect, conn)

                    val token: String? = withTimeoutOrNull(12_000) {
                        var found: String? = null
                        while (true) {
                            val pkt = c.receivePacket() ?: break
                            if (pkt.type == PacketType.RelayError) break
                            if (pkt.type == PacketType.RelayPaired) {
                                found = JSONObject(String(pkt.payload, Charsets.UTF_8)).getString("SessionToken")
                                break
                            }
                        }
                        found
                    }
                    c.close()
                    ctrl = null
                    if (token != null) {
                        val pipeUrl = PathUtils.buildRelaySessionUrl(relayUrl, token)
                        val p = WsTransportChannel(pipeUrl, "WssRelay")
                        pipe = p
                        if (withTimeoutOrNull(8_000) { p.awaitOpen() } == true) {
                            pipeOwned = true
                            return p to null
                        }
                    }
                }
            } catch (_: Exception) {
            } finally {
                ctrl?.close()
                if (!pipeOwned) pipe?.close()
            }
        }

        // Parallel race across Public MQTT-WSS Mesh brokers with signal publish retries
        onStatus?.invoke("Connecting via Serverless WSS Mesh...")
        val winner = CompletableDeferred<Pair<MqttPipeTransportChannel, SconPacket>>()
        val raceScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        val jobs = MqttWssClient.PUBLIC_BROKERS.map { brokerUrl ->
            raceScope.launch {
                val mqtt = MqttWssClient()
                var pipe: MqttPipeTransportChannel? = null
                var won = false
                try {
                    val cid = "sc_ac_${localStormId}_${UUID.randomUUID().toString().take(6)}"
                    if (!mqtt.connect(brokerUrl, cid)) return@launch
                    val token = UUID.randomUUID().toString().replace("-", "")
                    pipe = MqttPipeTransportChannel(mqtt, token, isInitiator = true)
                    pipe.subscribeRx()
                    val invite = JSONObject().apply {
                        put("Token", token)
                        put("FromStormId", localStormId)
                    }.toString().toByteArray(Charsets.UTF_8)

                    val keyDef = CompletableDeferred<SconPacket?>()
                    val rxJob = launch {
                        while (isActive && pipe.isConnected) {
                            val pkt = pipe.receivePacket() ?: break
                            if (pkt.type == PacketType.KeyExchange) {
                                keyDef.complete(pkt)
                                return@launch
                            }
                        }
                        keyDef.complete(null)
                    }

                    for (attempt in 0 until 4) {
                        if (winner.isCompleted || keyDef.isCompleted) break
                        mqtt.publish("sc/v1/s/$targetId", invite)
                        if (withTimeoutOrNull(1400) { keyDef.await() } != null) break
                    }

                    val hostKey = withTimeoutOrNull(4500) { keyDef.await() }
                    rxJob.cancel()
                    if (hostKey != null && winner.complete(pipe to hostKey)) {
                        won = true
                    }
                } catch (_: Exception) {
                } finally {
                    if (!won) {
                        pipe?.close() ?: mqtt.close()
                    }
                }
            }
        }

        val result = withTimeoutOrNull(12_000) { winner.await() }
        jobs.forEach { it.cancel() }
        raceScope.cancel()
        return result ?: error("Unable to reach peer on any relay or mesh broker")
    }

    private fun closeAndFinalizeDownload(tid: String, notify: Boolean = true): String? {
        val dl = activeDownloads.remove(tid) ?: return null
        runCatching { dl.stream.flush() }
        runCatching { dl.stream.close() }
        val actualSha = dl.digest.digest().joinToString("") { "%02X".format(it) }
        val msg = if (dl.expectedSha256.isNotBlank() && !actualSha.equals(dl.expectedSha256, ignoreCase = true)) {
            "SHA-256 mismatch: ${dl.file.name}"
        } else {
            "Saved: ${dl.file.absolutePath}"
        }
        if (notify) onTransferStatus?.invoke(msg)
        return msg
    }

    private suspend fun receiveLoop(enc: TransportChannel) {
        while (enc.isConnected) {
            val pkt = enc.receivePacket() ?: break
            bytesCount += pkt.payload.size
            when (pkt.type) {
                PacketType.MonitorList -> {
                    val arr = JSONArray(String(pkt.payload, Charsets.UTF_8))
                    val list = (0 until arr.length()).map { i ->
                        val o = arr.getJSONObject(i)
                        RemoteMonitor(o.getInt("Index"), o.getString("Name"), o.getInt("Width"), o.getInt("Height"), o.getBoolean("IsPrimary"))
                    }
                    onMonitors?.invoke(list)
                }

                PacketType.VideoFrameFull, PacketType.VideoFrameTiles -> {
                    decodeAndCompositeFrame(pkt.payload)
                    framesCount++
                }

                PacketType.AudioFrame -> {
                    if (audioEnabled) {
                        audioTrack?.write(pkt.payload, 0, pkt.payload.size)
                    }
                }

                PacketType.ClipboardData -> {
                    runCatching {
                        val obj = JSONObject(String(pkt.payload, Charsets.UTF_8))
                        if (!obj.optBoolean("IsImage", false)) {
                            val text = obj.optString("Text", "")
                            if (text.isNotEmpty()) onClipboardText?.invoke(text)
                        }
                    }
                }

                PacketType.FileListResp -> {
                    val obj = JSONObject(String(pkt.payload, Charsets.UTF_8))
                    val cur = obj.optString("CurrentPath", "")
                    val arr = obj.optJSONArray("Entries") ?: JSONArray()
                    val list = (0 until arr.length()).map { i ->
                        val e = arr.getJSONObject(i)
                        RemoteFileEntry(e.getString("Name"), e.getString("FullPath"), e.getBoolean("IsDirectory"), e.optLong("SizeBytes", 0))
                    }
                    onFileList?.invoke(cur, list)
                }

                PacketType.FileOperationResp -> {
                    val obj = JSONObject(String(pkt.payload, Charsets.UTF_8))
                    val ok = obj.optBoolean("Success", false)
                    val msg = obj.optString("Message", if (ok) "OK" else "Error")
                    onFileOpResult?.invoke(ok, msg)
                }

                PacketType.FileTransferInit -> {
                    val obj = JSONObject(String(pkt.payload, Charsets.UTF_8))
                    if (!obj.optBoolean("IsUploadToRemote", true)) {
                        val tid = obj.getString("TransferId")
                        val safeName = PathUtils.sanitizeFileName(obj.getString("FileName"))
                        val totalBytes = obj.optLong("TotalBytes", 0L)
                        val sha = obj.optString("Sha256Hex", "")
                        downloadsDir.mkdirs()
                        val dst = File(downloadsDir, safeName)
                        val dl = ActiveDownload(
                            stream = FileOutputStream(dst),
                            file = dst,
                            totalBytes = totalBytes,
                            receivedBytes = 0L,
                            expectedSha256 = sha,
                            digest = MessageDigest.getInstance("SHA-256")
                        )
                        activeDownloads[tid] = dl
                        if (totalBytes == 0L) {
                            closeAndFinalizeDownload(tid, notify = true)
                        } else {
                            onTransferStatus?.invoke("Downloading $safeName...")
                        }
                    }
                }

                PacketType.FileTransferChunk -> {
                    if (pkt.payload.size >= 36) {
                        val tid = String(pkt.payload, 0, 32, Charsets.US_ASCII).trim()
                        val dlen = ByteBuffer.wrap(pkt.payload, 32, 4).order(ByteOrder.LITTLE_ENDIAN).int
                        if (dlen >= 0 && 36 + dlen <= pkt.payload.size) {
                            activeDownloads[tid]?.let { dl ->
                                dl.stream.write(pkt.payload, 36, dlen)
                                dl.digest.update(pkt.payload, 36, dlen)
                                dl.receivedBytes += dlen
                                if (dl.totalBytes > 0L && dl.receivedBytes >= dl.totalBytes) {
                                    closeAndFinalizeDownload(tid, notify = true)
                                }
                            }
                        }
                    }
                }

                PacketType.FileTransferAck -> {
                    val obj = JSONObject(String(pkt.payload, Charsets.UTF_8))
                    val tid = obj.optString("TransferId", "")
                    val finalized = if (tid.isNotBlank()) closeAndFinalizeDownload(tid, notify = false) else null
                    val msg = obj.optString("Message", "").ifBlank { finalized ?: "Transfer finished" }
                    onTransferStatus?.invoke(msg)
                }

                PacketType.ChatMessage -> {
                    val obj = JSONObject(String(pkt.payload, Charsets.UTF_8))
                    onChat?.invoke(obj.optString("SenderName", "Peer"), obj.optString("Text", ""))
                }

                PacketType.Pong -> {
                    if (pkt.payload.size >= 8) {
                        val sentMs = ByteBuffer.wrap(pkt.payload).order(ByteOrder.LITTLE_ENDIAN).long
                        lastRttMs = maxOf(1, (System.currentTimeMillis() - sentMs).toInt())
                    }
                }

                PacketType.Disconnect -> break
                else -> {}
            }
        }
        onDisconnected?.invoke("Session closed")
    }

    private fun decodeAndCompositeFrame(data: ByteArray) {
        if (data.size < 10) return
        val bb = ByteBuffer.wrap(data).order(ByteOrder.LITTLE_ENDIAN)
        val frameW = bb.getInt(0)
        val frameH = bb.getInt(4)
        val count = bb.getShort(8).toInt() and 0xFFFF
        if (frameW <= 0 || frameH <= 0 || frameW > 16384 || frameH > 16384) return

        val bmpCfg = if (lowRamMode) Bitmap.Config.RGB_565 else Bitmap.Config.ARGB_8888
        var uiSnapshot: Bitmap? = null
        synchronized(bmpLock) {
            if (compositeBitmap == null || compositeBitmap!!.width != frameW || compositeBitmap!!.height != frameH) {
                compositeBitmap?.recycle()
                compositeBitmap = Bitmap.createBitmap(frameW, frameH, bmpCfg)
            }
            val canvas = Canvas(compositeBitmap!!)
            var off = 10
            for (i in 0 until count) {
                if (off + 20 > data.size) break
                val x = bb.getInt(off)
                val y = bb.getInt(off + 4)
                val jlen = bb.getInt(off + 16)
                if (jlen <= 0 || off + 20 + jlen > data.size) break
                val tileBmp = BitmapFactory.decodeByteArray(data, off + 20, jlen)
                if (tileBmp != null) {
                    canvas.drawBitmap(tileBmp, x.toFloat(), y.toFloat(), paint)
                    tileBmp.recycle()
                }
                off += 20 + jlen
            }
            // Deliver immutable snapshot copy so UI/RenderThread never reads a bitmap being mutated or recycled
            uiSnapshot = compositeBitmap!!.copy(bmpCfg, false)
        }
        uiSnapshot?.let { onFrame?.invoke(it) }
    }

    private suspend fun pingLoop() {
        while (isConnected) {
            try {
                val buf = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN).putLong(System.currentTimeMillis()).array()
                channel?.sendPacket(PacketType.Ping, buf)

                val now = System.currentTimeMillis()
                val sec = maxOf(0.25, (now - lastWindowMs) / 1000.0)
                val fps = framesCount / sec
                val mbps = (bytesCount * 8.0 / 1_000_000.0) / sec
                framesCount = 0
                bytesCount = 0
                lastWindowMs = now
                val w = compositeBitmap?.width ?: 0
                val h = compositeBitmap?.height ?: 0
                onTelemetry?.invoke(RemoteTelemetry(channel?.modeLabel ?: "Relay", fps, lastRttMs, mbps, w, h, sessionFingerprint))
            } catch (_: Exception) {}
            delay(1000)
        }
    }

    private fun initAudioTrack() {
        try {
            val minBuf = AudioTrack.getMinBufferSize(22050, AudioFormat.CHANNEL_OUT_MONO, AudioFormat.ENCODING_PCM_16BIT)
            audioTrack = AudioTrack.Builder()
                .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build())
                .setAudioFormat(AudioFormat.Builder().setSampleRate(22050).setEncoding(AudioFormat.ENCODING_PCM_16BIT).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build())
                .setBufferSizeInBytes(maxOf(minBuf, 4096))
                .setTransferMode(AudioTrack.MODE_STREAM)
                .build().apply { play() }
        } catch (_: Exception) {}
    }

    fun sendMouse(normX: Double, normY: Double, button: Int, action: Int, wheel: Int = 0) {
        scope.launch {
            val buf = ByteBuffer.allocate(20).order(ByteOrder.LITTLE_ENDIAN)
            buf.putDouble(normX.coerceIn(0.0, 1.0))
            buf.putDouble(normY.coerceIn(0.0, 1.0))
            buf.put(button.toByte())
            buf.put(action.toByte())
            buf.putShort(wheel.toShort())
            try { channel?.sendPacket(PacketType.InputMouse, buf.array()) } catch (_: Exception) {}
        }
    }

    fun sendKey(vk: Int, isUp: Boolean, unicode: Char? = null) {
        scope.launch {
            val buf = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN)
            buf.putShort(vk.toShort())
            buf.putShort(0)
            buf.put(if (isUp) 1 else 0)
            buf.put(0)
            buf.putShort((unicode?.code ?: 0).toShort())
            try { channel?.sendPacket(PacketType.InputKeyboard, buf.array()) } catch (_: Exception) {}
        }
    }

    fun selectMonitor(index: Int, quality: Int = 72) {
        scope.launch {
            val buf = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN).putInt(index).putInt(quality).array()
            try { channel?.sendPacket(PacketType.MonitorSelect, buf) } catch (_: Exception) {}
        }
    }

    fun sendSystemAction(kind: Int) {
        scope.launch {
            try { channel?.sendPacket(PacketType.SessionAction, byteArrayOf(kind.toByte())) } catch (_: Exception) {}
        }
    }

    fun sendClipboardText(text: String) {
        if (text.isEmpty()) return
        scope.launch {
            val hash = MessageDigest.getInstance("SHA-256")
                .digest(text.toByteArray(Charsets.UTF_8))
                .joinToString("") { "%02X".format(it) }
            val json = JSONObject().apply {
                put("IsImage", false)
                put("Text", text)
                put("ContentHash", hash)
            }.toString().toByteArray(Charsets.UTF_8)
            try { channel?.sendPacket(PacketType.ClipboardData, json) } catch (_: Exception) {}
        }
    }

    fun requestFileList(path: String) {
        scope.launch {
            try { channel?.sendPacket(PacketType.FileListReq, path.toByteArray(Charsets.UTF_8)) } catch (_: Exception) {}
        }
    }

    fun requestFileOperation(kind: Int, path: String, targetPath: String? = null) {
        scope.launch {
            val json = JSONObject().apply {
                put("Kind", kind)
                put("Path", path)
                if (targetPath != null) put("TargetPath", targetPath)
            }.toString().toByteArray(Charsets.UTF_8)
            try { channel?.sendPacket(PacketType.FileOperationReq, json) } catch (_: Exception) {}
        }
    }

    fun requestDownload(remotePath: String, fileName: String) {
        scope.launch {
            val tid = UUID.randomUUID().toString().replace("-", "")
            val json = JSONObject().apply {
                put("TransferId", tid)
                put("IsUploadToRemote", false)
                put("RemotePath", remotePath)
                put("FileName", fileName)
                put("TotalBytes", 0)
                put("Sha256Hex", "")
            }.toString().toByteArray(Charsets.UTF_8)
            try { channel?.sendPacket(PacketType.FileTransferInit, json) } catch (_: Exception) {}
        }
    }

    fun uploadFile(localFile: File, remoteDir: String, deleteAfterUpload: Boolean = false) {
        scope.launch {
            try {
                if (!localFile.exists() || !localFile.isFile) return@launch
                val tid = UUID.randomUUID().toString().replace("-", "")
                val remotePath = PathUtils.joinRemotePath(remoteDir, localFile.name)
                val totalSize = localFile.length()

                val digest = MessageDigest.getInstance("SHA-256")
                val hashBuf = ByteArray(65536)
                FileInputStream(localFile).use { fis ->
                    while (true) {
                        val r = fis.read(hashBuf)
                        if (r <= 0) break
                        digest.update(hashBuf, 0, r)
                    }
                }
                val sha = digest.digest().joinToString("") { "%02X".format(it) }

                val json = JSONObject().apply {
                    put("TransferId", tid)
                    put("IsUploadToRemote", true)
                    put("RemotePath", remotePath)
                    put("FileName", localFile.name)
                    put("TotalBytes", totalSize)
                    put("Sha256Hex", sha)
                }.toString().toByteArray(Charsets.UTF_8)
                channel?.sendPacket(PacketType.FileTransferInit, json)

                val tidBytes = tid.toByteArray(Charsets.US_ASCII)
                val chunkBuf = ByteArray(ProtocolConstants.FILE_CHUNK_BYTES)
                FileInputStream(localFile).use { fis ->
                    while (true) {
                        val len = fis.read(chunkBuf)
                        if (len <= 0) break
                        val chunk = ByteArray(36 + len)
                        System.arraycopy(tidBytes, 0, chunk, 0, 32)
                        ByteBuffer.wrap(chunk, 32, 4).order(ByteOrder.LITTLE_ENDIAN).putInt(len)
                        System.arraycopy(chunkBuf, 0, chunk, 36, len)
                        channel?.sendPacket(PacketType.FileTransferChunk, chunk)
                    }
                }
                onTransferStatus?.invoke("Uploaded ${localFile.name}")
            } finally {
                if (deleteAfterUpload) runCatching { localFile.delete() }
            }
        }
    }

    fun sendChat(text: String) {
        scope.launch {
            val json = JSONObject().apply {
                put("SenderName", android.os.Build.MODEL)
                put("Text", text)
                put("TimestampUtc", java.time.Instant.now().toString())
            }.toString().toByteArray(Charsets.UTF_8)
            try { channel?.sendPacket(PacketType.ChatMessage, json) } catch (_: Exception) {}
        }
    }

    fun setAudioEnabled(enabled: Boolean) {
        audioEnabled = enabled
    }

    fun disconnect() {
        try {
            activeDownloads.values.forEach { dl ->
                runCatching { dl.stream.flush() }
                runCatching { dl.stream.close() }
                if (dl.totalBytes > 0L && dl.receivedBytes < dl.totalBytes) {
                    runCatching { dl.file.delete() }
                }
            }
            activeDownloads.clear()
            sessionFingerprint = ""
            audioTrack?.stop()
            audioTrack?.release()
            audioTrack = null
            channel?.close()
            channel = null
        } catch (_: Exception) {}
    }

    fun destroy() {
        connectJob?.cancel()
        disconnect()
        synchronized(bmpLock) {
            compositeBitmap?.recycle()
            compositeBitmap = null
        }
        scope.cancel()
    }
}
