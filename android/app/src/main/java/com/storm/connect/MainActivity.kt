package com.storm.connect

import android.Manifest
import android.annotation.SuppressLint
import android.app.Activity
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Environment
import android.provider.OpenableColumns
import android.provider.Settings
import android.webkit.CookieManager
import android.webkit.JavascriptInterface
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Toast
import androidx.core.content.FileProvider
import org.json.JSONArray
import java.io.File
import java.io.FileOutputStream
import java.util.Locale

object StormAndroidHelpers {
    fun normalizeOsLanguage(langTag: String): String {
        val low = langTag.lowercase(Locale.ROOT).replace('_', '-')
        if (low.startsWith("pt")) return "pt-BR"
        val base = low.substringBefore('-')
        val supported = setOf(
            "de", "en", "es", "fr", "it", "vi", "be", "ru",
            "uk", "ur", "ar", "hi", "bn", "ja", "zh"
        )
        return if (base in supported) base else "en"
    }

    fun parseServerEndpoint(raw: String): Pair<Int, String> {
        val parts = raw.split(":", limit = 2)
        val port = parts.getOrNull(0)?.toIntOrNull() ?: 0
        val token = parts.getOrNull(1) ?: ""
        return port to token
    }

    fun isAllowedLocalUrl(url: String, port: Int): Boolean {
        return url == "about:blank" || url.startsWith("http://127.0.0.1:$port/")
    }

    fun sanitizePickedFileName(raw: String?): String {
        val base = (raw ?: "").replace('\\', '/').substringAfterLast('/').trim()
        val clean = base.replace(Regex("""[<>:"/\\|?*\u0000-\u001F]"""), "_")
        return if (clean.isBlank() || clean == "." || clean == "..") "upload.bin" else clean
    }
}

class MainActivity : Activity() {

    companion object {
        private const val REQ_PICK_FILES = 2101
        private const val REQ_NOTIFY = 2102
    }

    private lateinit var webView: WebView
    private var serverPort: Int = 0
    private var sessionToken: String = ""
    private var pendingPickMode: String = "upload"

    private val stormRoot: File
        get() = File(Environment.getExternalStorageDirectory(), "STORM CONNECT")

    private fun hasAllFilesAccess(): Boolean {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            Environment.isExternalStorageManager()
        } else {
            checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED
        }
    }

    private fun activeDataDir(): File {
        return if (hasAllFilesAccess()) {
            stormRoot.apply { mkdirs() }
        } else {
            File(filesDir, "storm_connect").apply { mkdirs() }
        }
    }

    private fun cleanupStaleUpdateApks(dataDir: File) {
        runCatching {
            val updDir = File(dataDir, "updates")
            updDir.listFiles()?.forEach { f ->
                if (f.isFile && (f.name.endsWith(".apk") || f.name.endsWith(".part"))) {
                    val ageMs = System.currentTimeMillis() - f.lastModified()
                    if (ageMs > 24 * 60 * 60 * 1000L) f.delete()
                }
            }
        }
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        @Suppress("DEPRECATION")
        window.statusBarColor = Color.parseColor("#141026")
        @Suppress("DEPRECATION")
        window.navigationBarColor = Color.parseColor("#141026")

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), REQ_NOTIFY)
        }

        val dataDir = activeDataDir()
        cleanupStaleUpdateApks(dataDir)
        val osLang = StormAndroidHelpers.normalizeOsLanguage(Locale.getDefault().toLanguageTag())
        val endpoint = RustCore.startServer(dataDir.absolutePath, osLang)
        val (port, token) = StormAndroidHelpers.parseServerEndpoint(endpoint)
        serverPort = port
        sessionToken = token

        // Keep active remote sessions alive in background
        val fgsIntent = Intent(this, StormBackgroundService::class.java)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            startForegroundService(fgsIntent)
        } else {
            startService(fgsIntent)
        }

        webView = WebView(this)
        webView.setBackgroundColor(Color.parseColor("#0D0B18"))
        val ws = webView.settings
        ws.javaScriptEnabled = true
        ws.domStorageEnabled = true
        ws.databaseEnabled = true
        ws.allowFileAccess = false
        ws.allowContentAccess = false
        ws.mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
        ws.useWideViewPort = true
        ws.loadWithOverviewMode = true

        CookieManager.getInstance().setAcceptCookie(true)
        webView.webChromeClient = WebChromeClient()
        webView.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView?, request: WebResourceRequest?): Boolean {
                val u = request?.url?.toString() ?: return false
                if (StormAndroidHelpers.isAllowedLocalUrl(u, serverPort)) return false
                if (u.startsWith("https://") || u.startsWith("http://")) {
                    runCatching { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(u))) }
                }
                return true
            }
        }
        webView.addJavascriptInterface(AndroidBridge(), "StormAndroid")
        setContentView(webView)

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            onBackInvokedDispatcher.registerOnBackInvokedCallback(
                android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT
            ) {
                webView.evaluateJavascript("window.__stormBack && window.__stormBack()", null)
            }
        }

        webView.loadUrl("http://127.0.0.1:$serverPort/?token=$sessionToken")

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R && !hasAllFilesAccess()) {
            val prefs = getSharedPreferences("storm_connect_prefs", Context.MODE_PRIVATE)
            if (!prefs.getBoolean("asked_all_files_once", false)) {
                prefs.edit().putBoolean("asked_all_files_once", true).apply()
                runCatching {
                    startActivity(
                        Intent(
                            Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION,
                            Uri.parse("package:$packageName")
                        )
                    )
                }
            }
        }
    }

    @Suppress("DEPRECATION")
    override fun onBackPressed() {
        if (::webView.isInitialized) {
            webView.evaluateJavascript("window.__stormBack && window.__stormBack()") { res ->
                if (res != "true") {
                    moveTaskToBack(true)
                }
            }
        } else {
            super.onBackPressed()
        }
    }

    @Suppress("DEPRECATION")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == REQ_PICK_FILES && resultCode == RESULT_OK && data != null) {
            val uris = mutableListOf<Uri>()
            val clip = data.clipData
            if (clip != null) {
                for (i in 0 until clip.itemCount) {
                    clip.getItemAt(i)?.uri?.let { uris.add(it) }
                }
            } else {
                data.data?.let { uris.add(it) }
            }
            val copied = JSONArray()
            val stagingDir = File(cacheDir, "picked_uploads").apply { mkdirs() }
            for (uri in uris) {
                copyUriToStaging(uri, stagingDir)?.let { copied.put(it.absolutePath) }
            }
            if (copied.length() > 0) {
                RustCore.onFilesPicked(copied.toString(), pendingPickMode)
            }
        }
    }

    private fun copyUriToStaging(uri: Uri, stagingDir: File): File? {
        return runCatching {
            var name: String? = null
            contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst()) name = c.getString(0)
            }
            val safe = StormAndroidHelpers.sanitizePickedFileName(name)
            val dst = File(stagingDir, safe)
            contentResolver.openInputStream(uri)?.use { inp ->
                FileOutputStream(dst).use { out -> inp.copyTo(out) }
            }
            dst
        }.getOrNull()
    }

    inner class AndroidBridge {
        @JavascriptInterface
        fun pickFiles(mode: String) {
            pendingPickMode = mode.ifBlank { "upload" }
            runOnUiThread {
                val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                    addCategory(Intent.CATEGORY_OPENABLE)
                    type = "*/*"
                    putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
                }
                @Suppress("DEPRECATION")
                startActivityForResult(intent, REQ_PICK_FILES)
            }
        }

        @JavascriptInterface
        fun pickFolder(target: String) {
            runOnUiThread {
                val dir = activeDataDir().let { File(it, "Downloads").apply { mkdirs() } }
                RustCore.onFolderPicked(dir.absolutePath, target)
            }
        }

        @JavascriptInterface
        fun openExternal(url: String) {
            if (url.startsWith("https://") || url.startsWith("http://")) {
                runOnUiThread {
                    runCatching { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url))) }
                }
            }
        }

        @JavascriptInterface
        fun copyText(text: String) {
            runOnUiThread {
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                cm.setPrimaryClip(ClipData.newPlainText("STORM CONNECT", text))
            }
        }

        @JavascriptInterface
        fun installApk(path: String) {
            runOnUiThread {
                val f = File(path)
                if (!f.exists()) return@runOnUiThread
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !packageManager.canRequestPackageInstalls()) {
                    Toast.makeText(this@MainActivity, "Allow installing updates from STORM CONNECT", Toast.LENGTH_LONG).show()
                    runCatching {
                        startActivity(
                            Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName"))
                        )
                    }
                    return@runOnUiThread
                }
                val uri = FileProvider.getUriForFile(this@MainActivity, "$packageName.fileprovider", f)
                val intent = Intent(Intent.ACTION_VIEW).apply {
                    setDataAndType(uri, "application/vnd.android.package-archive")
                    addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
                }
                runCatching { startActivity(intent) }
            }
        }

        @JavascriptInterface
        fun exitApp() {
            runOnUiThread {
                stopService(Intent(this@MainActivity, StormBackgroundService::class.java))
                finishAndRemoveTask()
            }
        }
    }
}
