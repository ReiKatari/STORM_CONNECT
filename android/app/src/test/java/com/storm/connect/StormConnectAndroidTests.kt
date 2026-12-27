package com.storm.connect

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class StormConnectAndroidTests {

    @Test
    fun osLanguageNormalization_supportsAll16CanonicalLanguages() {
        val cases = mapOf(
            "de-DE" to "de",
            "en-US" to "en",
            "es-MX" to "es",
            "fr-CA" to "fr",
            "it-IT" to "it",
            "pt-BR" to "pt-BR",
            "pt-PT" to "pt-BR",
            "vi-VN" to "vi",
            "be-BY" to "be",
            "ru-RU" to "ru",
            "uk-UA" to "uk",
            "ur-PK" to "ur",
            "ar-SA" to "ar",
            "hi-IN" to "hi",
            "bn-BD" to "bn",
            "ja-JP" to "ja",
            "zh-CN" to "zh",
            "sv-SE" to "en"
        )
        for ((input, expected) in cases) {
            assertEquals("Mismatch for $input", expected, StormAndroidHelpers.normalizeOsLanguage(input))
        }
    }

    @Test
    fun endpointParsingAndLocalhostGuard() {
        val (port, token) = StormAndroidHelpers.parseServerEndpoint("54321:deadbeef1234")
        assertEquals(54321, port)
        assertEquals("deadbeef1234", token)

        assertTrue(StormAndroidHelpers.isAllowedLocalUrl("http://127.0.0.1:54321/?token=abc", 54321))
        assertTrue(StormAndroidHelpers.isAllowedLocalUrl("about:blank", 54321))
        assertFalse(StormAndroidHelpers.isAllowedLocalUrl("http://127.0.0.1:9999/", 54321))
        assertFalse(StormAndroidHelpers.isAllowedLocalUrl("https://evil.example.com/", 54321))
    }

    @Test
    fun pickedFileNameSanitization_blocksPathTraversal() {
        assertEquals("secret.txt", StormAndroidHelpers.sanitizePickedFileName("""..\..\evil\secret.txt"""))
        assertEquals("upload.bin", StormAndroidHelpers.sanitizePickedFileName(".."))
        assertEquals("upload.bin", StormAndroidHelpers.sanitizePickedFileName("."))
        assertEquals("upload.bin", StormAndroidHelpers.sanitizePickedFileName(""))
        assertEquals("report_2026.pdf", StormAndroidHelpers.sanitizePickedFileName("report:2026.pdf"))
    }
}
