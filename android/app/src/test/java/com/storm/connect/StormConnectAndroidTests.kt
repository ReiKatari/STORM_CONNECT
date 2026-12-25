package com.storm.connect

import com.storm.connect.engine.PathUtils
import com.storm.connect.protocol.FrameCodec
import com.storm.connect.protocol.PacketType
import com.storm.connect.protocol.StormCrypto
import com.storm.connect.protocol.SystemActionKind
import com.storm.connect.ui.StormUiCatalog
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder

class StormConnectAndroidTests {

    @Test
    fun crypto_ecdhAesGcmRoundtrip_andSymmetricSasFingerprint() {
        val client = StormCrypto()
        val host = StormCrypto()

        client.deriveKeys(host.localPublicKeyUncompressed, isInitiator = true)
        host.deriveKeys(client.localPublicKeyUncompressed, isInitiator = false)

        assertTrue(client.sessionFingerprint.matches(Regex("^[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}$")))
        assertEquals(client.sessionFingerprint, host.sessionFingerprint)

        val plain = "STORM CONNECT 1.4.0 E2EE payload".toByteArray(Charsets.UTF_8)
        val enc = client.encrypt(plain)
        assertArrayEquals(plain, host.decrypt(enc))

        // Replay must be rejected
        var replayBlocked = false
        try {
            host.decrypt(enc)
        } catch (_: IllegalArgumentException) {
            replayBlocked = true
        }
        assertTrue(replayBlocked)

        val other = StormCrypto()
        val otherFp = StormCrypto.computeSasFingerprint(client.localPublicKeyUncompressed, other.localPublicKeyUncompressed)
        assertNotEquals(client.sessionFingerprint, otherFp)
    }

    @Test
    fun crypto_pbkdf2ChallengeProof_verifiesAndRejectsWrongSecret() {
        val salt = ByteArray(16) { it.toByte() }
        val nonce = ByteArray(32) { (it * 3).toByte() }
        val stored = StormCrypto.hashPassword("StormSecret9!", salt)
        val goodProof = StormCrypto.computeChallengeProof("StormSecret9!", salt, nonce)
        val badProof = StormCrypto.computeChallengeProof("WrongPassword", salt, nonce)

        assertTrue(StormCrypto.verifyChallengeProof(stored, nonce, goodProof))
        assertFalse(StormCrypto.verifyChallengeProof(stored, nonce, badProof))
    }

    @Test
    fun protocol_frameEncodeAndDeflateRoundtrip() {
        val body = "STORM-CONNECT-FRAME-".repeat(40).toByteArray(Charsets.UTF_8)
        val compressed = FrameCodec.compress(body)
        assertTrue(compressed.size < body.size)
        assertArrayEquals(body, FrameCodec.decompress(compressed))

        val raw = FrameCodec.encodePlain(PacketType.ChatMessage, body, 0)
        val bb = ByteBuffer.wrap(raw).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(0x4E4F4353, bb.getInt(0))
        assertEquals(PacketType.ChatMessage.id, raw[5])
        assertEquals(body.size, bb.getInt(7))
    }

    @Test
    fun uiCatalog_16CanonicalLanguages_completeAndZeroForbiddenDashes() {
        val expectedCodes = listOf(
            "de", "en", "es", "fr", "it", "pt-BR", "vi", "be",
            "ru", "uk", "ur", "ar", "hi", "bn", "ja", "zh"
        )
        assertEquals(expectedCodes, StormUiCatalog.languages.map { it.first })
        assertTrue(StormUiCatalog.isRtl("ar"))
        assertTrue(StormUiCatalog.isRtl("ur"))
        assertFalse(StormUiCatalog.isRtl("ru"))
        assertFalse(StormUiCatalog.isRtl("en"))

        val forbidden = listOf('\u2012', '\u2013', '\u2014', '\u2015')
        for ((code, endonym) in StormUiCatalog.languages) {
            assertFalse("Forbidden dash in endonym $code", forbidden.any { endonym.contains(it) })
            for (key in StormUiCatalog.allKeys) {
                val valStr = StormUiCatalog.t(code, key)
                assertTrue("Empty translation for $code.$key", valStr.isNotBlank())
                assertFalse("Forbidden dash in $code.$key", forbidden.any { valStr.contains(it) })
            }
        }
    }

    @Test
    fun uiCatalog_11CanonicalFonts_centuryGothicDefault() {
        assertEquals(11, StormUiCatalog.fonts.size)
        assertEquals("Century Gothic", StormUiCatalog.fonts.first().name)
    }

    @Test
    fun pathUtils_parentJoinSanitizeAndRelayUrl() {
        assertEquals("""C:\Users""", PathUtils.computeParentRemotePath("""C:\Users\ReiKa"""))
        assertEquals("""C:\""", PathUtils.computeParentRemotePath("""C:\Users"""))
        assertEquals("", PathUtils.computeParentRemotePath("""C:\"""))
        assertEquals("/home", PathUtils.computeParentRemotePath("/home/user"))
        assertEquals("/", PathUtils.computeParentRemotePath("/home"))
        assertEquals("secret.txt", PathUtils.sanitizeFileName("""..\..\evil\secret.txt"""))
        assertEquals("""D:\Work\a.bin""", PathUtils.joinRemotePath("""D:\Work""", "a.bin"))
        assertEquals("/tmp/a.bin", PathUtils.joinRemotePath("/tmp", "a.bin"))
        assertEquals(
            "wss://stormgamesworld.ru/prefix/session/abc123?role=initiator",
            PathUtils.buildRelaySessionUrl("wss://stormgamesworld.ru/prefix/connect-relay", "abc123")
        )
        // Verify exact wire parity with .NET ProtocolConstants.SystemActionKind
        assertEquals(3, SystemActionKind.OPEN_TASK_MANAGER)
        assertEquals(2, SystemActionKind.LOCK_WORKSTATION)
        assertEquals(4, SystemActionKind.OPEN_RUN_DIALOG)
        assertEquals(6, SystemActionKind.SEND_ALT_TAB)
        assertEquals(8, SystemActionKind.REQUEST_KEY_FRAME)
        assertEquals(9, SystemActionKind.MOVE_WINDOW_NEXT_MONITOR)
    }
}
