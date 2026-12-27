package com.storm.connect

import android.Manifest
import android.app.Activity
import android.app.ActivityManager
import android.app.AlertDialog
import android.app.GameManager
import android.app.GameState
import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Environment
import android.provider.OpenableColumns
import android.provider.Settings
import android.text.Editable
import android.text.InputType
import android.text.TextWatcher
import android.view.GestureDetector
import android.view.Gravity
import android.view.HapticFeedbackConstants
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.InputMethodManager
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.GridLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.app.ActivityCompat
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import com.storm.connect.engine.DiscoveredLanDevice
import com.storm.connect.engine.LanDiscoveryManager
import com.storm.connect.engine.PathUtils
import com.storm.connect.engine.RemoteMonitor
import com.storm.connect.engine.RemoteSessionClient
import com.storm.connect.protocol.FileOpKind
import com.storm.connect.protocol.ProtocolConstants
import com.storm.connect.protocol.SystemActionKind
import com.storm.connect.ui.StormAccent
import com.storm.connect.ui.StormTheme
import com.storm.connect.ui.StormUiCatalog
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL
import kotlin.math.abs
import kotlin.random.Random

class MainActivity : AppCompatActivity() {
    private val uiScope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private lateinit var stormRootDir: File
    private lateinit var downloadsDir: File
    private lateinit var updatesDir: File
    private lateinit var prefs: android.content.SharedPreferences

    private var configuredLang = "auto"
    private var currentLang = StormUiCatalog.detectSystemLanguage()
    private var currentThemeIdx = 0
    private var currentAccentIdx = 0
    private var currentFontIdx = 0
    private var currentScaleIdx = 0
    private var activeNavTab = 0
    private var activeSettingsSubTab = 0
    private var myStormId = ""
    private var audioEnabled = true
    private var storageIsPublicRoot = false

    private val scalePresets = listOf("auto" to 1.0f, "75" to 0.85f, "85" to 0.92f, "100" to 1.0f, "115" to 1.12f, "125" to 1.20f, "150" to 1.32f)

    private lateinit var lanManager: LanDiscoveryManager
    private lateinit var sessionClient: RemoteSessionClient

    private lateinit var rootLayout: LinearLayout
    private lateinit var headerLayout: LinearLayout
    private lateinit var bodyContainer: LinearLayout
    private lateinit var navBar: LinearLayout
    private val navButtons = mutableListOf<Button>()

    private lateinit var tabDashboard: ScrollView
    private lateinit var tabViewer: LinearLayout
    private lateinit var tabFiles: LinearLayout
    private lateinit var tabSettings: ScrollView

    // Track cards & bold field labels for live theme updates
    private val styledCards = mutableListOf<LinearLayout>()
    private val styledFieldLabels = mutableListOf<TextView>()
    private val semanticEmeraldBtns = mutableSetOf<Button>()
    private val semanticAmberBtns = mutableSetOf<Button>()
    private val semanticDangerBtns = mutableSetOf<Button>()
    private val secondaryBtns = mutableSetOf<Button>()

    // Dashboard controls
    private lateinit var txtSubtitle: TextView
    private lateinit var lblMyId: TextView
    private lateinit var txtMyIdValue: TextView
    private lateinit var edtTarget: EditText
    private lateinit var btnConnect: Button
    private lateinit var txtStatus: TextView
    private lateinit var lblLan: TextView
    private lateinit var lanListLayout: LinearLayout

    // Viewer controls
    private lateinit var spinnerMonitors: Spinner
    private lateinit var btnViewerActions: Button
    private lateinit var btnViewerKeyboard: Button
    private lateinit var btnViewerClip: Button
    private lateinit var btnViewerAudio: Button
    private lateinit var btnDisc: Button
    private lateinit var txtViewerHud: TextView
    private lateinit var remoteImageView: ImageView
    private lateinit var hiddenKeyboardInput: EditText
    private var suppressMonitorSpinner = false

    // Viewer Matrix zoom/pan + touch state
    private val imageMatrixState = Matrix()
    private var zoomScale = 1f
    private var panX = 0f
    private var panY = 0f
    private var lastFrameW = 0
    private var lastFrameH = 0
    private var lastMoveSentMs = 0L
    private var wasPinchingOrScrolling = false
    private var prevTwoFingerY = 0f
    private var prevPanX = 0f
    private var prevPanY = 0f
    private lateinit var scaleDetector: ScaleGestureDetector
    private lateinit var gestureDetector: GestureDetector

    // Files controls
    private lateinit var txtRemotePath: TextView
    private lateinit var btnFilesUp: Button
    private lateinit var btnFilesRefresh: Button
    private lateinit var btnFilesUpload: Button
    private lateinit var btnFilesNewFolder: Button
    private lateinit var fileListLayout: LinearLayout

    // Settings 5 sub-tabs (Appearance, System, Backup, Guide, About)
    private val subTabBtns = mutableListOf<Button>()
    private lateinit var paneAppearance: LinearLayout
    private lateinit var paneSystem: LinearLayout
    private lateinit var paneBackup: LinearLayout
    private lateinit var paneGuide: LinearLayout
    private lateinit var paneAbout: LinearLayout
    private lateinit var lblLang: TextView
    private lateinit var lblTheme: TextView
    private lateinit var lblAccent: TextView
    private lateinit var lblFont: TextView
    private lateinit var lblScale: TextView
    private lateinit var spLang: Spinner
    private lateinit var spScale: Spinner
    private lateinit var lblPreviewTitle: TextView
    private lateinit var txtPreviewMeta: TextView
    private lateinit var lblRelay: TextView
    private lateinit var edtRelayUrl: EditText
    private lateinit var btnSettingsCheckUpdates: Button
    private lateinit var btnBackupExport: Button
    private lateinit var btnBackupImport: Button
    private lateinit var txtBackupStatus: TextView
    private lateinit var edtGuideSearch: EditText
    private lateinit var txtGuideBody: TextView
    private lateinit var txtAboutDesc: TextView
    private lateinit var btnAboutCheckUpdates: Button
    private lateinit var kpiLabels: MutableList<TextView>
    private lateinit var kpiValMode: TextView
    private lateinit var kpiValAccess: TextView
    private lateinit var txtAckTitle: TextView
    private lateinit var txtAckBody: TextView

    private var lastLanDevices: List<DiscoveredLanDevice> = emptyList()
    private var currentMonitors: List<RemoteMonitor> = emptyList()
    private var currentRemotePath = ""
    private var suppressLangSpinner = false
    private var suppressScaleSpinner = false

    private val filePickerLauncher = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { res ->
        if (res.resultCode == Activity.RESULT_OK) {
            res.data?.data?.let { uri -> copyUriAndUpload(uri) }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        prefs = getSharedPreferences("storm_connect_prefs", MODE_PRIVATE)
        val rawId = prefs.getString("storm_id", null)?.filter { it.isDigit() }
        myStormId = if (rawId != null && rawId.length == 9) rawId else {
            val id = "${Random.nextInt(100, 1000)}${Random.nextInt(100, 1000)}${Random.nextInt(100, 1000)}"
            prefs.edit().putString("storm_id", id).apply()
            id
        }
        configuredLang = prefs.getString("lang", "auto") ?: "auto"
        currentLang = StormUiCatalog.resolveLanguage(configuredLang)
        currentThemeIdx = prefs.getInt("theme_idx", 0)
        currentAccentIdx = prefs.getInt("accent_idx", 0)
        currentFontIdx = prefs.getInt("font_idx", 0)
        currentScaleIdx = prefs.getInt("scale_idx", 0).coerceIn(0, scalePresets.lastIndex)

        resolveAndInitStorageDirs()
        maybePromptStoragePermissionOnce()

        val am = getSystemService(Context.ACTIVITY_SERVICE) as? ActivityManager
        val isLowRam = am?.isLowRamDevice == true

        lanManager = LanDiscoveryManager(myStormId)
        sessionClient = RemoteSessionClient(myStormId, downloadsDir, lowRamMode = isLowRam)
        wireSessionCallbacks()

        buildUi()
        applyWindowInsets()
        applyThemeAndLocale()
        setupBackNavigation()

        lanManager.start { devices ->
            runOnUiThread {
                lastLanDevices = devices
                renderLanDevices(devices)
            }
        }
    }

    private fun dp(v: Float): Float = v * resources.displayMetrics.density
    private fun dpInt(v: Int): Int = (v * resources.displayMetrics.density).toInt()

    private fun setupBackNavigation() {
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                when (activeNavTab) {
                    2 -> {
                        val parent = PathUtils.computeParentRemotePath(currentRemotePath)
                        if (currentRemotePath.isNotBlank() && parent != currentRemotePath) {
                            sessionClient.requestFileList(parent)
                        } else {
                            switchTab(0)
                        }
                    }
                    1 -> {
                        if (sessionClient.isConnected) {
                            AlertDialog.Builder(this@MainActivity)
                                .setTitle("STORM CONNECT")
                                .setMessage(StormUiCatalog.t(currentLang, "disconnect") + "?")
                                .setPositiveButton(StormUiCatalog.t(currentLang, "disconnect")) { _, _ ->
                                    sessionClient.disconnect()
                                    switchTab(0)
                                }
                                .setNegativeButton(StormUiCatalog.t(currentLang, "cancel"), null)
                                .show()
                        } else {
                            switchTab(0)
                        }
                    }
                    3 -> switchTab(0)
                    else -> {
                        isEnabled = false
                        onBackPressedDispatcher.onBackPressed()
                    }
                }
            }
        })
    }

    override fun onResume() {
        super.onResume()
        val prevPublic = storageIsPublicRoot
        resolveAndInitStorageDirs()
        if (::sessionClient.isInitialized) {
            sessionClient.downloadsDir = downloadsDir
        }
        if (prevPublic != storageIsPublicRoot && ::txtStatus.isInitialized) {
            applyThemeAndLocale()
        }
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        resolveAndInitStorageDirs()
        if (::sessionClient.isInitialized) {
            sessionClient.downloadsDir = downloadsDir
        }
        if (::txtStatus.isInitialized) {
            applyThemeAndLocale()
        }
    }

    private fun resolveAndInitStorageDirs() {
        val publicRoot = File(Environment.getExternalStorageDirectory(), "STORM CONNECT")
        val canUsePublic = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            Environment.isExternalStorageManager()
        } else {
            ContextCompat.checkSelfPermission(this, Manifest.permission.WRITE_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED
        }

        val chosen = if (canUsePublic && ensureDirWritable(publicRoot)) {
            storageIsPublicRoot = true
            publicRoot
        } else {
            storageIsPublicRoot = false
            val appFallback = File(getExternalFilesDir(null) ?: filesDir, "STORM CONNECT")
            ensureDirWritable(appFallback)
            appFallback
        }

        stormRootDir = chosen
        downloadsDir = File(chosen, "downloads")
        updatesDir = File(chosen, "updates")
        listOf("settings", "downloads", "screenshots", "logs", "updates").forEach { sub ->
            runCatching { File(chosen, sub).mkdirs() }
        }
    }

    private fun ensureDirWritable(dir: File): Boolean = runCatching {
        if (!dir.exists()) dir.mkdirs()
        dir.exists() && dir.canWrite()
    }.getOrDefault(false)

    private fun maybePromptStoragePermissionOnce() {
        val isTv = packageManager.hasSystemFeature(PackageManager.FEATURE_LEANBACK)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            if (!Environment.isExternalStorageManager() && !isTv && !prefs.getBoolean("storage_prompt_shown", false)) {
                prefs.edit().putBoolean("storage_prompt_shown", true).apply()
                AlertDialog.Builder(this)
                    .setTitle(StormUiCatalog.t(currentLang, "storage_perm_title"))
                    .setMessage(StormUiCatalog.t(currentLang, "storage_perm_msg"))
                    .setPositiveButton(StormUiCatalog.t(currentLang, "storage_perm_grant")) { _, _ ->
                        val intent = Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:$packageName"))
                        runCatching { startActivity(intent) }.onFailure {
                            runCatching { startActivity(Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION)) }
                        }
                    }
                    .setNegativeButton(StormUiCatalog.t(currentLang, "storage_perm_skip"), null)
                    .show()
            }
        } else {
            val granted = ContextCompat.checkSelfPermission(this, Manifest.permission.WRITE_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED
            if (!granted && !prefs.getBoolean("storage_prompt_shown", false)) {
                prefs.edit().putBoolean("storage_prompt_shown", true).apply()
                ActivityCompat.requestPermissions(this, arrayOf(Manifest.permission.READ_EXTERNAL_STORAGE, Manifest.permission.WRITE_EXTERNAL_STORAGE), 1001)
            }
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED &&
                !prefs.getBoolean("notif_prompt_shown", false)) {
                prefs.edit().putBoolean("notif_prompt_shown", true).apply()
                ActivityCompat.requestPermissions(this, arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1002)
            }
        }
    }

    private fun setHighRefreshRateForViewer(active: Boolean) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            val targetModeId = if (active) {
                display?.supportedModes?.maxByOrNull { it.refreshRate }?.modeId ?: 0
            } else 0
            window.attributes = window.attributes.apply {
                preferredDisplayModeId = targetModeId
            }
        }
        if (active && Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            runCatching {
                val gm = getSystemService(GameManager::class.java)
                gm?.setGameState(GameState(false, GameState.MODE_GAMEPLAY_UNINTERRUPTIBLE))
            }
        }
    }

    private fun applyWindowInsets() {
        ViewCompat.setOnApplyWindowInsetsListener(rootLayout) { _, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            headerLayout.setPadding(dpInt(14) + bars.left, dpInt(10) + bars.top, dpInt(14) + bars.right, dpInt(8))
            navBar.setPadding(dpInt(8) + bars.left, dpInt(6), dpInt(8) + bars.right, dpInt(8) + bars.bottom)
            insets
        }
    }

    private fun buildUi() {
        kpiLabels = mutableListOf()
        styledCards.clear()
        styledFieldLabels.clear()
        rootLayout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

        // Header
        headerLayout = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dpInt(14), dpInt(10), dpInt(14), dpInt(8))
        }
        val titleRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        val logo = ImageView(this).apply {
            setImageResource(R.mipmap.ic_launcher)
            val sz = dpInt(36)
            layoutParams = LinearLayout.LayoutParams(sz, sz).apply { marginEnd = dpInt(10) }
        }
        val titleCol = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val txtTitle = TextView(this).apply {
            text = "STORM CONNECT"
            textSize = 18f
            setTypeface(null, Typeface.BOLD)
        }
        txtSubtitle = TextView(this).apply { textSize = 11.5f }
        titleCol.addView(txtTitle)
        titleCol.addView(txtSubtitle)
        titleRow.addView(logo)
        titleRow.addView(titleCol)
        headerLayout.addView(titleRow)
        rootLayout.addView(headerLayout)

        bodyContainer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f)
        }

        // 1. Dashboard Tab
        tabDashboard = ScrollView(this)
        val dashStack = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dpInt(12), dpInt(10), dpInt(12), dpInt(12))
        }

        val idCard = createCard()
        lblMyId = createFieldLabel("")
        val safeId = myStormId.padEnd(9, '0')
        txtMyIdValue = TextView(this).apply {
            text = "${safeId.substring(0, 3)} ${safeId.substring(3, 6)} ${safeId.substring(6, 9)}"
            textDirection = View.TEXT_DIRECTION_LTR
            textSize = 26f
            setTypeface(null, Typeface.BOLD)
        }
        idCard.addView(lblMyId)
        idCard.addView(txtMyIdValue)
        dashStack.addView(idCard)

        val connCard = createCard()
        edtTarget = createStyledInput("")
        btnConnect = createVolumetricButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            connectTo(edtTarget.text.toString())
        }
        txtStatus = TextView(this).apply {
            textSize = 12f
            setPadding(0, dpInt(8), 0, 0)
        }
        connCard.addView(edtTarget)
        connCard.addView(btnConnect)
        connCard.addView(txtStatus)
        dashStack.addView(connCard)

        val lanCard = createCard()
        lblLan = createFieldLabel("")
        lanListLayout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        lanCard.addView(lblLan)
        lanCard.addView(lanListLayout)
        dashStack.addView(lanCard)

        tabDashboard.addView(dashStack)
        bodyContainer.addView(tabDashboard)

        // 2. Remote Viewer Tab (always LTR for precise coordinates, Matrix zoom/pan + soft/hw keyboard)
        tabViewer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutDirection = View.LAYOUT_DIRECTION_LTR
            visibility = View.GONE
            setPadding(dpInt(8), dpInt(6), dpInt(8), dpInt(6))
        }
        val viewerBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        spinnerMonitors = Spinner(this).apply {
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                override fun onItemSelected(parent: AdapterView<*>?, view: View?, pos: Int, id: Long) {
                    if (suppressMonitorSpinner) return
                    currentMonitors.getOrNull(pos)?.let { sessionClient.selectMonitor(it.index) }
                }
                override fun onNothingSelected(parent: AdapterView<*>?) {}
            }
        }
        btnDisc = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            sessionClient.disconnect()
            switchTab(0)
        }.also { semanticDangerBtns.add(it) }
        viewerBar.addView(spinnerMonitors)
        viewerBar.addView(btnDisc)

        val viewerActionsBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            setPadding(0, dpInt(6), 0, dpInt(4))
        }
        btnViewerActions = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            showSystemActionsMenu()
        }
        btnViewerKeyboard = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            toggleSoftKeyboardForRemote()
        }.also { semanticAmberBtns.add(it) }
        btnViewerClip = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            sendLocalClipboardToRemote()
        }
        btnViewerAudio = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            audioEnabled = !audioEnabled
            sessionClient.setAudioEnabled(audioEnabled)
            updateAudioBtnLabel()
        }.also { semanticEmeraldBtns.add(it) }
        viewerActionsBar.addView(btnViewerActions)
        viewerActionsBar.addView(btnViewerKeyboard)
        viewerActionsBar.addView(btnViewerClip)
        viewerActionsBar.addView(btnViewerAudio)

        // Hidden keyboard capture input for soft IME typing directly into remote host
        hiddenKeyboardInput = EditText(this).apply {
            layoutParams = LinearLayout.LayoutParams(1, 1)
            alpha = 0f
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {
                    if (!sessionClient.isConnected || s.isNullOrEmpty()) return
                    val added = s.subSequence(start, start + count).toString()
                    for (ch in added) {
                        sessionClient.sendKey(0, false, ch)
                        sessionClient.sendKey(0, true, ch)
                    }
                    text.clear()
                }
                override fun afterTextChanged(s: Editable?) {}
            })
            setOnKeyListener { _, keyCode, event ->
                if (!sessionClient.isConnected) return@setOnKeyListener false
                val vk = mapAndroidKeyToWindowsVk(keyCode)
                if (vk != 0) {
                    sessionClient.sendKey(vk, event.action == KeyEvent.ACTION_UP, null)
                    return@setOnKeyListener true
                }
                false
            }
        }

        txtViewerHud = createFieldLabel("").apply { setPadding(dpInt(4), dpInt(4), dpInt(4), dpInt(6)) }
        remoteImageView = ImageView(this).apply {
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f)
            scaleType = ImageView.ScaleType.MATRIX
            setBackgroundColor(Color.BLACK)
        }
        setupViewerGestures()

        tabViewer.addView(viewerBar)
        tabViewer.addView(viewerActionsBar)
        tabViewer.addView(hiddenKeyboardInput)
        tabViewer.addView(txtViewerHud)
        tabViewer.addView(remoteImageView)
        bodyContainer.addView(tabViewer)

        // 3. Files Tab
        tabFiles = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            visibility = View.GONE
            setPadding(dpInt(12), dpInt(8), dpInt(12), dpInt(8))
        }
        txtRemotePath = createFieldLabel("/").apply {
            textDirection = View.TEXT_DIRECTION_LTR
            textSize = 12.5f
            setPadding(0, 0, 0, dpInt(8))
        }
        val fileBtnRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        btnFilesUp = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            val parent = PathUtils.computeParentRemotePath(currentRemotePath)
            sessionClient.requestFileList(parent)
        }.also { secondaryBtns.add(it) }
        btnFilesRefresh = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            sessionClient.requestFileList(currentRemotePath)
        }.also { semanticAmberBtns.add(it) }
        btnFilesUpload = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            launchUploadPickerWithFallback()
        }.also { semanticEmeraldBtns.add(it) }
        btnFilesNewFolder = createSmallButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            showNewFolderDialog()
        }
        fileBtnRow.addView(btnFilesUp)
        fileBtnRow.addView(btnFilesRefresh)
        fileBtnRow.addView(btnFilesUpload)
        fileBtnRow.addView(btnFilesNewFolder)

        val fileScroll = ScrollView(this).apply {
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f).apply { topMargin = dpInt(8) }
        }
        fileListLayout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        fileScroll.addView(fileListLayout)
        tabFiles.addView(txtRemotePath)
        tabFiles.addView(fileBtnRow)
        tabFiles.addView(fileScroll)
        bodyContainer.addView(tabFiles)

        // 4. Settings Tab with Canonical Sub-Tabs: Appearance, System, Backup, Guide, About
        tabSettings = ScrollView(this).apply { visibility = View.GONE }
        val setStack = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dpInt(12), dpInt(10), dpInt(12), dpInt(14))
        }
        val subBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = dpInt(10) }
        }
        subTabBtns.clear()
        repeat(5) { idx ->
            val b = Button(this).apply {
                isAllCaps = false
                textSize = 11f
                setPadding(dpInt(4), dpInt(6), dpInt(4), dpInt(6))
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = if (idx < 4) dpInt(4) else 0 }
                setOnClickListener {
                    it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                    switchSettingsSubTab(idx)
                }
            }
            subTabBtns.add(b)
            subBar.addView(b)
        }
        setStack.addView(subBar)

        // Sub-pane 0: Appearance (with live appearancePreview & UI Scale)
        paneAppearance = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val appCard = createCard()
        val (langLbl, langSp) = createLabeledSpinner(buildLanguageOptions(), findSelectedLangIndex()) { idx ->
            configuredLang = if (idx == 0) "auto" else StormUiCatalog.languages[idx - 1].first
            currentLang = StormUiCatalog.resolveLanguage(configuredLang)
            prefs.edit().putString("lang", configuredLang).apply()
            applyThemeAndLocale()
        }
        lblLang = langLbl
        spLang = langSp
        appCard.addView(wrapColumn(lblLang, spLang))

        val (thLbl, thSp) = createLabeledSpinner(StormUiCatalog.themes.map { it.name }, currentThemeIdx) { idx ->
            currentThemeIdx = idx
            prefs.edit().putInt("theme_idx", idx).apply()
            applyThemeAndLocale()
        }
        lblTheme = thLbl
        appCard.addView(wrapColumn(lblTheme, thSp))

        val (acLbl, acSp) = createLabeledSpinner(StormUiCatalog.accents.map { it.name }, currentAccentIdx) { idx ->
            currentAccentIdx = idx
            prefs.edit().putInt("accent_idx", idx).apply()
            applyThemeAndLocale()
        }
        lblAccent = acLbl
        appCard.addView(wrapColumn(lblAccent, acSp))

        val (fnLbl, fnSp) = createLabeledSpinner(StormUiCatalog.fonts.map { it.name }, currentFontIdx) { idx ->
            currentFontIdx = idx
            prefs.edit().putInt("font_idx", idx).apply()
            applyThemeAndLocale()
        }
        lblFont = fnLbl
        appCard.addView(wrapColumn(lblFont, fnSp))

        val (scLbl, scSp) = createLabeledSpinner(buildScaleOptions(), currentScaleIdx) { idx ->
            currentScaleIdx = idx
            prefs.edit().putInt("scale_idx", idx).apply()
            applyThemeAndLocale()
        }
        lblScale = scLbl
        spScale = scSp
        appCard.addView(wrapColumn(lblScale, spScale))
        paneAppearance.addView(appCard)

        // Live appearancePreview card
        val previewCard = createCard().apply { tag = "appearancePreview" }
        lblPreviewTitle = createFieldLabel("")
        txtPreviewMeta = TextView(this).apply { textSize = 12f; setPadding(0, dpInt(4), 0, 0) }
        previewCard.addView(lblPreviewTitle)
        previewCard.addView(txtPreviewMeta)
        paneAppearance.addView(previewCard)
        setStack.addView(paneAppearance)

        // Sub-pane 1: System (Relay + Updates)
        paneSystem = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        val sysCard = createCard()
        lblRelay = createFieldLabel("")
        edtRelayUrl = createStyledInput(prefs.getString("relay_url", ProtocolConstants.DEFAULT_RELAY_URL) ?: "").apply {
            addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
                override fun afterTextChanged(s: Editable?) {
                    prefs.edit().putString("relay_url", s?.toString()?.trim() ?: "").apply()
                }
            })
        }
        btnSettingsCheckUpdates = createVolumetricButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            checkAndroidUpdates()
        }
        sysCard.addView(lblRelay)
        sysCard.addView(edtRelayUrl)
        sysCard.addView(btnSettingsCheckUpdates)
        paneSystem.addView(sysCard)
        setStack.addView(paneSystem)

        // Sub-pane 2: Backup (Export/Import JSON)
        paneBackup = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        val backupCard = createCard()
        btnBackupExport = createVolumetricButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.CONFIRM)
            exportSettingsBackup()
        }
        btnBackupImport = createVolumetricButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.CONFIRM)
            importSettingsBackup()
        }.also { semanticEmeraldBtns.add(it) }
        txtBackupStatus = createFieldLabel("").apply { setPadding(0, dpInt(8), 0, 0) }
        backupCard.addView(btnBackupExport)
        backupCard.addView(btnBackupImport)
        backupCard.addView(txtBackupStatus)
        paneBackup.addView(backupCard)
        setStack.addView(paneBackup)

        // Sub-pane 3: Guide with live search (guide-shell)
        paneGuide = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE; tag = "guide-shell" }
        val guideCard = createCard()
        edtGuideSearch = createStyledInput("").apply {
            addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {
                    filterGuideText(s?.toString() ?: "")
                }
                override fun afterTextChanged(s: Editable?) {}
            })
        }
        txtGuideBody = TextView(this).apply { textSize = 12.5f; setLineSpacing(4f, 1.15f); setPadding(0, dpInt(8), 0, 0) }
        guideCard.addView(edtGuideSearch)
        guideCard.addView(txtGuideBody)
        paneGuide.addView(guideCard)
        setStack.addView(paneGuide)

        // Sub-pane 4: Canonical 3-block About (Hero + 3x2 KPI + Acknowledgments)
        paneAbout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        val ver = getInstalledVersionName()

        val heroCard = createCard()
        val heroRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.TOP }
        val heroIcon = ImageView(this).apply {
            setImageResource(R.mipmap.ic_launcher)
            val sz = dpInt(56)
            layoutParams = LinearLayout.LayoutParams(sz, sz).apply { marginEnd = dpInt(12) }
        }
        val heroCol = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        }
        heroCol.addView(TextView(this).apply { text = "STORM CONNECT"; textSize = 19f; setTypeface(null, Typeface.BOLD) })
        heroCol.addView(createFieldLabel(ver).apply { textSize = 12.5f })
        txtAboutDesc = TextView(this).apply { textSize = 12f; setPadding(0, dpInt(4), 0, dpInt(8)) }
        heroCol.addView(txtAboutDesc)
        heroRow.addView(heroIcon)
        heroRow.addView(heroCol)
        heroCard.addView(heroRow)

        val heroBtnRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        btnAboutCheckUpdates = createSmallButton("") { checkAndroidUpdates() }
        val btnSgw = createSmallButton("STORM GAMES WORLD") { openExternalUrl("https://stormgamesworld.ru/programs?repo=STORM_CONNECT") }.also { secondaryBtns.add(it) }
        val btnGh = createSmallButton("GitHub") { openExternalUrl("https://github.com/ReiKatari/STORM_CONNECT") }.also { secondaryBtns.add(it) }
        heroBtnRow.addView(btnAboutCheckUpdates)
        heroBtnRow.addView(btnSgw)
        heroBtnRow.addView(btnGh)
        heroCard.addView(heroBtnRow)
        paneAbout.addView(heroCard)

        val kpiGrid = GridLayout(this).apply {
            columnCount = 3
            rowCount = 2
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = dpInt(10) }
        }
        val kpiValues = listOf(ver, "Android", "SCON E2EE", "APK", "WSS Mesh", "Client")
        repeat(6) { i ->
            val tile = createCard().apply {
                setPadding(dpInt(10), dpInt(8), dpInt(10), dpInt(8))
                layoutParams = GridLayout.LayoutParams().apply {
                    width = 0
                    columnSpec = GridLayout.spec(i % 3, 1f)
                    rowSpec = GridLayout.spec(i / 3)
                    setMargins(dpInt(3), dpInt(3), dpInt(3), dpInt(3))
                }
            }
            val l = createFieldLabel("").apply { textSize = 10.5f }
            val v = TextView(this).apply { text = kpiValues[i]; textSize = 13f; setTypeface(null, Typeface.BOLD) }
            kpiLabels.add(l)
            if (i == 3) kpiValMode = v
            if (i == 5) kpiValAccess = v
            tile.addView(l)
            tile.addView(v)
            kpiGrid.addView(tile)
        }
        paneAbout.addView(kpiGrid)

        val ackCard = createCard()
        txtAckTitle = createFieldLabel("").apply { textSize = 13f }
        txtAckBody = TextView(this).apply { textSize = 12f; setPadding(0, dpInt(4), 0, 0) }
        ackCard.addView(txtAckTitle)
        ackCard.addView(txtAckBody)
        paneAbout.addView(ackCard)
        setStack.addView(paneAbout)

        tabSettings.addView(setStack)
        bodyContainer.addView(tabSettings)

        rootLayout.addView(bodyContainer)

        // Bottom Navigation Dock
        navBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            setPadding(dpInt(8), dpInt(6), dpInt(8), dpInt(10))
        }
        navButtons.clear()
        repeat(4) { idx ->
            val btn = Button(this).apply {
                isAllCaps = false
                textSize = 11.5f
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = if (idx < 3) dpInt(5) else 0 }
                setOnClickListener {
                    it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                    switchTab(idx)
                }
            }
            navButtons.add(btn)
            navBar.addView(btn)
        }
        rootLayout.addView(navBar)
        setContentView(rootLayout)
    }

    private fun setupViewerGestures() {
        scaleDetector = ScaleGestureDetector(this, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
            override fun onScaleBegin(detector: ScaleGestureDetector): Boolean {
                wasPinchingOrScrolling = true
                return true
            }
            override fun onScale(detector: ScaleGestureDetector): Boolean {
                zoomScale = (zoomScale * detector.scaleFactor).coerceIn(1f, 4f)
                if (zoomScale <= 1.02f) {
                    zoomScale = 1f
                    panX = 0f
                    panY = 0f
                }
                applyViewerMatrix()
                return true
            }
        })

        gestureDetector = GestureDetector(this, object : GestureDetector.SimpleOnGestureListener() {
            override fun onSingleTapConfirmed(e: MotionEvent): Boolean {
                mapTouchToNormalizedVideo(remoteImageView, e.x, e.y)?.let { (nx, ny) ->
                    sessionClient.sendMouse(nx, ny, 1, 1)
                    sessionClient.sendMouse(nx, ny, 1, 2)
                }
                return true
            }
            override fun onDoubleTap(e: MotionEvent): Boolean {
                mapTouchToNormalizedVideo(remoteImageView, e.x, e.y)?.let { (nx, ny) ->
                    sessionClient.sendMouse(nx, ny, 1, 1)
                    sessionClient.sendMouse(nx, ny, 1, 2)
                    sessionClient.sendMouse(nx, ny, 1, 1)
                    sessionClient.sendMouse(nx, ny, 1, 2)
                }
                return true
            }
            override fun onLongPress(e: MotionEvent) {
                remoteImageView.performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
                mapTouchToNormalizedVideo(remoteImageView, e.x, e.y)?.let { (nx, ny) ->
                    sessionClient.sendMouse(nx, ny, 2, 1)
                    sessionClient.sendMouse(nx, ny, 2, 2)
                }
            }
        })

        remoteImageView.setOnTouchListener { v, ev ->
            scaleDetector.onTouchEvent(ev)
            if (ev.pointerCount == 2) {
                wasPinchingOrScrolling = true
                val avgY = (ev.getY(0) + ev.getY(1)) * 0.5f
                if (ev.actionMasked == MotionEvent.ACTION_POINTER_DOWN) {
                    prevTwoFingerY = avgY
                } else if (ev.actionMasked == MotionEvent.ACTION_MOVE && !scaleDetector.isInProgress) {
                    val dy = avgY - prevTwoFingerY
                    if (abs(dy) > 12f) {
                        prevTwoFingerY = avgY
                        mapTouchToNormalizedVideo(v as ImageView, ev.getX(0), ev.getY(0))?.let { (nx, ny) ->
                            val delta = if (dy > 0) 120 else -120
                            sessionClient.sendMouse(nx, ny, 0, 3, delta)
                        }
                    }
                }
                return@setOnTouchListener true
            }

            if (ev.pointerCount == 1) {
                if (ev.actionMasked == MotionEvent.ACTION_DOWN) {
                    wasPinchingOrScrolling = false
                    prevPanX = ev.x
                    prevPanY = ev.y
                } else if (ev.actionMasked == MotionEvent.ACTION_MOVE && !wasPinchingOrScrolling) {
                    if (zoomScale > 1.05f) {
                        panX += ev.x - prevPanX
                        panY += ev.y - prevPanY
                        prevPanX = ev.x
                        prevPanY = ev.y
                        applyViewerMatrix()
                    } else {
                        val now = System.currentTimeMillis()
                        if (now - lastMoveSentMs >= 20L) {
                            lastMoveSentMs = now
                            mapTouchToNormalizedVideo(v as ImageView, ev.x, ev.y)?.let { (nx, ny) ->
                                sessionClient.sendMouse(nx, ny, 0, 0)
                            }
                        }
                    }
                }
                if (!wasPinchingOrScrolling) {
                    gestureDetector.onTouchEvent(ev)
                }
                if (ev.actionMasked == MotionEvent.ACTION_UP || ev.actionMasked == MotionEvent.ACTION_CANCEL) {
                    wasPinchingOrScrolling = false
                }
            }
            true
        }
    }

    private fun applyViewerMatrix() {
        val vw = remoteImageView.width.toFloat()
        val vh = remoteImageView.height.toFloat()
        if (vw <= 0f || vh <= 0f || lastFrameW <= 0 || lastFrameH <= 0) return

        val baseScale = minOf(vw / lastFrameW.toFloat(), vh / lastFrameH.toFloat())
        val finalScale = baseScale * zoomScale
        val contentW = lastFrameW * finalScale
        val contentH = lastFrameH * finalScale

        val maxPanX = maxOf(0f, (contentW - vw) * 0.5f)
        val maxPanY = maxOf(0f, (contentH - vh) * 0.5f)
        panX = panX.coerceIn(-maxPanX, maxPanX)
        panY = panY.coerceIn(-maxPanY, maxPanY)

        val dx = (vw - contentW) * 0.5f + panX
        val dy = (vh - contentH) * 0.5f + panY

        imageMatrixState.reset()
        imageMatrixState.postScale(finalScale, finalScale)
        imageMatrixState.postTranslate(dx, dy)
        remoteImageView.imageMatrix = imageMatrixState
    }

    private fun toggleSoftKeyboardForRemote() {
        hiddenKeyboardInput.requestFocus()
        val imm = getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager
        imm.showSoftInput(hiddenKeyboardInput, InputMethodManager.SHOW_IMPLICIT)
    }

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (activeNavTab == 1 && sessionClient.isConnected && event.keyCode != KeyEvent.KEYCODE_BACK && event.keyCode != KeyEvent.KEYCODE_VOLUME_UP && event.keyCode != KeyEvent.KEYCODE_VOLUME_DOWN) {
            val vk = mapAndroidKeyToWindowsVk(event.keyCode)
            if (vk != 0) {
                if (event.action == KeyEvent.ACTION_DOWN || event.action == KeyEvent.ACTION_UP) {
                    sessionClient.sendKey(vk, event.action == KeyEvent.ACTION_UP, null)
                }
                return true
            }
        }
        return super.dispatchKeyEvent(event)
    }

    private fun mapAndroidKeyToWindowsVk(keyCode: Int): Int = when (keyCode) {
        KeyEvent.KEYCODE_ENTER -> 0x0D
        KeyEvent.KEYCODE_DEL -> 0x08
        KeyEvent.KEYCODE_FORWARD_DEL -> 0x2E
        KeyEvent.KEYCODE_TAB -> 0x09
        KeyEvent.KEYCODE_ESCAPE -> 0x1B
        KeyEvent.KEYCODE_SPACE -> 0x20
        KeyEvent.KEYCODE_DPAD_LEFT -> 0x25
        KeyEvent.KEYCODE_DPAD_UP -> 0x26
        KeyEvent.KEYCODE_DPAD_RIGHT -> 0x27
        KeyEvent.KEYCODE_DPAD_DOWN -> 0x28
        KeyEvent.KEYCODE_MOVE_HOME -> 0x24
        KeyEvent.KEYCODE_MOVE_END -> 0x23
        KeyEvent.KEYCODE_PAGE_UP -> 0x21
        KeyEvent.KEYCODE_PAGE_DOWN -> 0x22
        else -> 0
    }

    private fun buildLanguageOptions(): List<String> {
        val osCode = StormUiCatalog.detectSystemLanguage()
        val autoLabel = "${StormUiCatalog.t(currentLang, "lbl_auto_os")} - ${StormUiCatalog.getEndonym(osCode)}"
        return listOf(autoLabel) + StormUiCatalog.languages.map { it.second }
    }

    private fun buildScaleOptions(): List<String> =
        scalePresets.map { (k, _) -> if (k == "auto") StormUiCatalog.t(currentLang, "scale_auto") else "$k%" }

    private fun findSelectedLangIndex(): Int {
        if (configuredLang.equals("auto", ignoreCase = true)) return 0
        val idx = StormUiCatalog.languages.indexOfFirst { it.first.equals(configuredLang, ignoreCase = true) }
        return if (idx >= 0) idx + 1 else 0
    }

    private fun switchTab(idx: Int) {
        activeNavTab = idx
        tabDashboard.visibility = if (idx == 0) View.VISIBLE else View.GONE
        tabViewer.visibility = if (idx == 1) View.VISIBLE else View.GONE
        tabFiles.visibility = if (idx == 2) View.VISIBLE else View.GONE
        tabSettings.visibility = if (idx == 3) View.VISIBLE else View.GONE
        setHighRefreshRateForViewer(idx == 1)
        updateTabHighlights()
    }

    private fun switchSettingsSubTab(idx: Int) {
        activeSettingsSubTab = idx
        paneAppearance.visibility = if (idx == 0) View.VISIBLE else View.GONE
        paneSystem.visibility = if (idx == 1) View.VISIBLE else View.GONE
        paneBackup.visibility = if (idx == 2) View.VISIBLE else View.GONE
        paneGuide.visibility = if (idx == 3) View.VISIBLE else View.GONE
        paneAbout.visibility = if (idx == 4) View.VISIBLE else View.GONE
        updateTabHighlights()
    }

    private fun filterGuideText(query: String) {
        val full = StormUiCatalog.t(currentLang, "guide_body")
        val q = query.trim()
        if (q.isEmpty()) {
            txtGuideBody.text = full
            return
        }
        val matching = full.lines().filter { it.contains(q, ignoreCase = true) }
        txtGuideBody.text = if (matching.isEmpty()) "-" else matching.joinToString("\n")
    }

    private fun exportSettingsBackup() {
        runCatching {
            val file = File(File(stormRootDir, "settings"), "storm_connect_backup.json")
            file.parentFile?.mkdirs()
            val obj = JSONObject().apply {
                put("schema", "storm.connect.backup/1")
                put("language", configuredLang)
                put("theme_idx", currentThemeIdx)
                put("accent_idx", currentAccentIdx)
                put("font_idx", currentFontIdx)
                put("scale_idx", currentScaleIdx)
                put("relay_url", edtRelayUrl.text.toString().trim())
            }
            file.writeText(obj.toString(2), Charsets.UTF_8)
            txtBackupStatus.text = "${StormUiCatalog.t(currentLang, "backup_saved")}: ${file.absolutePath}"
        }.onFailure { err ->
            txtBackupStatus.text = err.message ?: "Error"
        }
    }

    private fun importSettingsBackup() {
        runCatching {
            val file = File(File(stormRootDir, "settings"), "storm_connect_backup.json")
            if (!file.exists()) error("Backup not found: ${file.name}")
            val obj = JSONObject(file.readText(Charsets.UTF_8))
            configuredLang = obj.optString("language", configuredLang)
            currentLang = StormUiCatalog.resolveLanguage(configuredLang)
            currentThemeIdx = obj.optInt("theme_idx", currentThemeIdx).coerceIn(0, StormUiCatalog.themes.lastIndex)
            currentAccentIdx = obj.optInt("accent_idx", currentAccentIdx).coerceIn(0, StormUiCatalog.accents.lastIndex)
            currentFontIdx = obj.optInt("font_idx", currentFontIdx).coerceIn(0, StormUiCatalog.fonts.lastIndex)
            currentScaleIdx = obj.optInt("scale_idx", currentScaleIdx).coerceIn(0, scalePresets.lastIndex)
            val relay = obj.optString("relay_url", "")
            edtRelayUrl.setText(relay)
            prefs.edit()
                .putString("lang", configuredLang)
                .putInt("theme_idx", currentThemeIdx)
                .putInt("accent_idx", currentAccentIdx)
                .putInt("font_idx", currentFontIdx)
                .putInt("scale_idx", currentScaleIdx)
                .putString("relay_url", relay)
                .apply()
            applyThemeAndLocale()
            txtBackupStatus.text = StormUiCatalog.t(currentLang, "backup_loaded")
        }.onFailure { err ->
            txtBackupStatus.text = err.message ?: "Error"
        }
    }

    private fun applyThemeAndLocale() {
        fun t(k: String) = StormUiCatalog.t(currentLang, k)
        val theme = StormUiCatalog.themes[currentThemeIdx.coerceIn(0, StormUiCatalog.themes.lastIndex)]
        val accent = StormUiCatalog.accents[currentAccentIdx.coerceIn(0, StormUiCatalog.accents.lastIndex)]
        val tfRegular = StormUiCatalog.resolveTypeface(this, currentFontIdx, bold = false)
        val tfBold = StormUiCatalog.resolveTypeface(this, currentFontIdx, bold = true)
        val scaleFactor = scalePresets[currentScaleIdx.coerceIn(0, scalePresets.lastIndex)].second

        rootLayout.layoutDirection = if (StormUiCatalog.isRtl(currentLang)) View.LAYOUT_DIRECTION_RTL else View.LAYOUT_DIRECTION_LTR
        tabViewer.layoutDirection = View.LAYOUT_DIRECTION_LTR

        rootLayout.setBackgroundColor(theme.bgPrimary)
        headerLayout.setBackgroundColor(theme.bgSecondary)
        navBar.setBackgroundColor(theme.bgSecondary)
        window.statusBarColor = theme.bgSecondary
        window.navigationBarColor = theme.bgPrimary

        txtSubtitle.text = t("subtitle")
        lblMyId.text = t("my_id")
        edtTarget.hint = t("target_hint")
        btnConnect.text = t("connect")
        lblLan.text = t("lan_title")
        if (!sessionClient.isConnected) {
            txtStatus.text = "${t("storage_ok")}: ${stormRootDir.absolutePath}"
            txtViewerHud.text = t("viewer_idle")
        }

        btnDisc.text = t("disconnect")
        btnViewerActions.text = t("actions")
        btnViewerKeyboard.text = t("keyboard_btn")
        btnViewerClip.text = t("clipboard")
        updateAudioBtnLabel()

        btnFilesUp.text = t("files_up")
        btnFilesRefresh.text = t("files_refresh")
        btnFilesUpload.text = t("files_upload")
        btnFilesNewFolder.text = t("files_new_folder")

        val subLabels = listOf(t("sub_appearance"), t("sub_system"), t("sub_backup"), t("sub_guide"), t("sub_about"))
        subTabBtns.forEachIndexed { i, b -> b.text = subLabels[i] }

        lblLang.text = t("lbl_language")
        lblTheme.text = t("lbl_theme")
        lblAccent.text = t("lbl_accent")
        lblFont.text = t("lbl_font")
        lblScale.text = t("lbl_scale")
        lblPreviewTitle.text = t("preview_title")
        txtPreviewMeta.text = "${theme.name} | ${accent.name} | ${StormUiCatalog.fonts[currentFontIdx].name} | ${StormUiCatalog.getEndonym(currentLang)}"

        suppressLangSpinner = true
        spLang.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, buildLanguageOptions())
        spLang.setSelection(findSelectedLangIndex(), false)
        suppressLangSpinner = false

        suppressScaleSpinner = true
        spScale.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, buildScaleOptions())
        spScale.setSelection(currentScaleIdx, false)
        suppressScaleSpinner = false

        lblRelay.text = t("relay_url")
        btnSettingsCheckUpdates.text = t("check_updates")
        btnBackupExport.text = t("backup_export")
        btnBackupImport.text = t("backup_import")
        edtGuideSearch.hint = t("guide_search")
        filterGuideText(edtGuideSearch.text.toString())

        txtAboutDesc.text = t("about_desc")
        btnAboutCheckUpdates.text = t("check_updates")
        val kKeys = listOf("kpi_version", "kpi_platform", "kpi_protocol", "kpi_mode", "kpi_engine", "kpi_access")
        kpiLabels.forEachIndexed { i, tv -> tv.text = t(kKeys[i]) }
        kpiValMode.text = if (storageIsPublicRoot) t("kpi_val_public") else t("kpi_val_app")
        kpiValAccess.text = t("kpi_val_client")
        txtAckTitle.text = t("ack_title")
        txtAckBody.text = t("ack_body")

        val navLabels = listOf(t("nav_connect"), t("nav_viewer"), t("nav_files"), t("nav_settings"))
        navButtons.forEachIndexed { i, b -> b.text = navLabels[i] }

        // Thin 1px faceted bevel surfaces on all cards (STORM HYPER VELVET 2.0.0)
        val panelRadius = dp(9f)
        styledCards.forEach { card ->
            card.background = GradientDrawable(
                GradientDrawable.Orientation.TL_BR,
                intArrayOf(theme.cardBg, theme.bgSecondary)
            ).apply {
                setStroke(1, theme.facetTop)
                cornerRadius = panelRadius
            }
        }

        // Law 61 colored accents on section headers
        lblMyId.setTextColor(StormUiCatalog.iconColor(theme, "emerald"))
        lblLan.setTextColor(StormUiCatalog.iconColor(theme, "sky"))
        lblPreviewTitle.setTextColor(StormUiCatalog.iconColor(theme, "cyan"))
        txtSubtitle.setTextColor(theme.textSecondary)
        txtMyIdValue.setTextColor(if (theme.isLight && accent.name == "Platinum") accent.btnTop else accent.primary)
        txtStatus.setTextColor(theme.textSecondary)
        txtBackupStatus.setTextColor(StormUiCatalog.iconColor(theme, "emerald"))

        applyStyleRecursive(rootLayout, theme, accent, tfRegular, tfBold, scaleFactor)
        updateTabHighlights()
        renderLanDevices(lastLanDevices)
    }

    private fun updateTabHighlights() {
        val theme = StormUiCatalog.themes[currentThemeIdx.coerceIn(0, StormUiCatalog.themes.lastIndex)]
        val accent = StormUiCatalog.accents[currentAccentIdx.coerceIn(0, StormUiCatalog.accents.lastIndex)]
        navButtons.forEachIndexed { idx, btn -> styleSelectableButton(btn, idx == activeNavTab, theme, accent) }
        subTabBtns.forEachIndexed { idx, btn -> styleSelectableButton(btn, idx == activeSettingsSubTab, theme, accent) }
    }

    private fun styleSelectableButton(btn: Button, selected: Boolean, theme: StormTheme, accent: StormAccent) {
        val r = dp(7f)
        if (selected) {
            btn.setTextColor(Color.WHITE)
            btn.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(accent.btnTop, accent.btnBot)).apply {
                setStroke(1, Color.argb(90, 255, 255, 255))
                cornerRadius = r
            }
        } else {
            btn.setTextColor(theme.textPrimary)
            btn.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(theme.surface2, theme.bgSecondary)).apply {
                setStroke(1, theme.facetTop)
                cornerRadius = r
            }
        }
    }

    private fun updateAudioBtnLabel() {
        btnViewerAudio.text = StormUiCatalog.t(currentLang, if (audioEnabled) "audio_on" else "audio_off")
    }

    private fun applyStyleRecursive(v: View, theme: StormTheme, accent: StormAccent, tfReg: Typeface, tfBold: Typeface, scale: Float) {
        val ctrlRadius = dp(7f)
        when (v) {
            is EditText -> {
                v.setTextColor(theme.textPrimary)
                v.setHintTextColor(theme.textSecondary)
                v.typeface = tfReg
                v.textSize = 13f * scale
                v.background = GradientDrawable().apply {
                    setColor(theme.bgPrimary)
                    setStroke(1, theme.facetTop)
                    cornerRadius = ctrlRadius
                }
            }
            is Button -> {
                v.typeface = tfBold
                if (v in navButtons || v in subTabBtns) return
                when {
                    v in semanticEmeraldBtns -> {
                        v.setTextColor(Color.WHITE)
                        v.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(StormUiCatalog.btnEmerald.first, StormUiCatalog.btnEmerald.second)).apply {
                            setStroke(1, Color.argb(72, 255, 255, 255))
                            cornerRadius = ctrlRadius
                        }
                    }
                    v in semanticAmberBtns -> {
                        v.setTextColor(Color.WHITE)
                        v.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(StormUiCatalog.btnAmber.first, StormUiCatalog.btnAmber.second)).apply {
                            setStroke(1, Color.argb(72, 255, 255, 255))
                            cornerRadius = ctrlRadius
                        }
                    }
                    v in semanticDangerBtns -> {
                        v.setTextColor(Color.WHITE)
                        v.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(StormUiCatalog.btnDanger.first, StormUiCatalog.btnDanger.second)).apply {
                            setStroke(1, Color.argb(72, 255, 255, 255))
                            cornerRadius = ctrlRadius
                        }
                    }
                    v in secondaryBtns -> {
                        v.setTextColor(theme.textPrimary)
                        v.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(theme.surface2, theme.bgSecondary)).apply {
                            setStroke(1, theme.facetTop)
                            cornerRadius = ctrlRadius
                        }
                    }
                    else -> {
                        v.setTextColor(Color.WHITE)
                        v.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(accent.btnTop, accent.btnBot)).apply {
                            setStroke(1, Color.argb(72, 255, 255, 255))
                            cornerRadius = ctrlRadius
                        }
                    }
                }
            }
            is TextView -> {
                val isBoldLabel = v in styledFieldLabels || v.typeface?.isBold == true
                v.typeface = if (isBoldLabel) tfBold else tfReg
                if (v !== txtMyIdValue && v !== txtSubtitle && v !== txtStatus && v !== lblMyId && v !== lblLan && v !== lblPreviewTitle && v !== txtBackupStatus) {
                    v.setTextColor(if (v in styledFieldLabels) theme.labelText else theme.textPrimary)
                }
            }
            is ViewGroup -> {
                for (i in 0 until v.childCount) applyStyleRecursive(v.getChildAt(i), theme, accent, tfReg, tfBold, scale)
            }
        }
    }

    private fun createCard(): LinearLayout {
        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dpInt(12), dpInt(10), dpInt(12), dpInt(10))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = dpInt(10) }
        }
        styledCards.add(card)
        return card
    }

    private fun createFieldLabel(text: String): TextView = TextView(this).apply {
        this.text = text
        textSize = 11.5f
        setTypeface(null, Typeface.BOLD)
    }.also { styledFieldLabels.add(it) }

    private fun createStyledInput(initial: String): EditText = EditText(this).apply {
        setText(initial)
        textDirection = View.TEXT_DIRECTION_LTR
        setPadding(dpInt(10), dpInt(8), dpInt(10), dpInt(8))
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
            topMargin = dpInt(4)
            bottomMargin = dpInt(4)
        }
    }

    private fun createVolumetricButton(label: String, onClick: (View) -> Unit): Button = Button(this).apply {
        text = label
        isAllCaps = false
        textSize = 12.5f
        minHeight = dpInt(38)
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = dpInt(6) }
        setOnClickListener(onClick)
    }

    private fun createSmallButton(label: String, onClick: (View) -> Unit): Button = Button(this).apply {
        text = label
        isAllCaps = false
        textSize = 11.5f
        minHeight = dpInt(34)
        setPadding(dpInt(8), dpInt(4), dpInt(8), dpInt(4))
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginEnd = dpInt(6) }
        setOnClickListener(onClick)
    }

    private fun wrapColumn(label: TextView, view: View): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = dpInt(8) }
        addView(label)
        addView(view)
    }

    private fun createLabeledSpinner(items: List<String>, selected: Int, onPick: (Int) -> Unit): Pair<TextView, Spinner> {
        val lbl = createFieldLabel("")
        val sp = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, items)
            setSelection(selected, false)
            onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                var init = true
                override fun onItemSelected(p: AdapterView<*>?, v: View?, pos: Int, id: Long) {
                    if (init) { init = false; return }
                    if (suppressLangSpinner && this@apply === spLang) return
                    if (suppressScaleSpinner && this@apply === spScale) return
                    onPick(pos)
                }
                override fun onNothingSelected(p: AdapterView<*>?) {}
            }
        }
        return lbl to sp
    }

    private fun mapTouchToNormalizedVideo(img: ImageView, touchX: Float, touchY: Float): Pair<Double, Double>? {
        val drawable = img.drawable ?: return null
        val dW = drawable.intrinsicWidth.toFloat()
        val dH = drawable.intrinsicHeight.toFloat()
        if (dW <= 0f || dH <= 0f) return null
        val rect = RectF(0f, 0f, dW, dH)
        img.imageMatrix.mapRect(rect)
        if (rect.width() <= 0f || rect.height() <= 0f) return null
        val nx = ((touchX - rect.left) / rect.width()).toDouble().coerceIn(0.0, 1.0)
        val ny = ((touchY - rect.top) / rect.height()).toDouble().coerceIn(0.0, 1.0)
        return nx to ny
    }

    private fun showSystemActionsMenu() {
        fun t(k: String) = StormUiCatalog.t(currentLang, k)
        val items = arrayOf(t("action_taskmgr"), t("action_lock"), t("action_winr"), t("action_alttab"), t("action_keyframe"))
        val kinds = intArrayOf(
            SystemActionKind.OPEN_TASK_MANAGER,
            SystemActionKind.LOCK_WORKSTATION,
            SystemActionKind.OPEN_RUN_DIALOG,
            SystemActionKind.SEND_ALT_TAB,
            SystemActionKind.REQUEST_KEY_FRAME
        )
        AlertDialog.Builder(this)
            .setTitle(t("actions"))
            .setItems(items) { _, which -> sessionClient.sendSystemAction(kinds[which]) }
            .show()
    }

    private fun sendLocalClipboardToRemote() {
        val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        val txt = cm.primaryClip?.getItemAt(0)?.coerceToText(this)?.toString().orEmpty()
        if (txt.isNotEmpty()) {
            sessionClient.sendClipboardText(txt)
            Toast.makeText(this, StormUiCatalog.t(currentLang, "send_clipboard"), Toast.LENGTH_SHORT).show()
        }
    }

    private fun launchUploadPickerWithFallback() {
        try {
            val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                addCategory(Intent.CATEGORY_OPENABLE)
                type = "*/*"
            }
            filePickerLauncher.launch(intent)
        } catch (_: ActivityNotFoundException) {
            try {
                val fallback = Intent(Intent.ACTION_GET_CONTENT).apply {
                    addCategory(Intent.CATEGORY_OPENABLE)
                    type = "*/*"
                }
                filePickerLauncher.launch(fallback)
            } catch (_: Throwable) {
                showBuiltinFileBrowser(stormRootDir) { file -> sessionClient.uploadFile(file, currentRemotePath) }
            }
        } catch (_: Throwable) {
            showBuiltinFileBrowser(stormRootDir) { file -> sessionClient.uploadFile(file, currentRemotePath) }
        }
    }

    private fun showBuiltinFileBrowser(dir: File, onPickFile: (File) -> Unit) {
        val entries = dir.listFiles()?.sortedWith(compareBy({ !it.isDirectory }, { it.name.lowercase() })) ?: emptyList()
        val labels = mutableListOf<String>()
        val targets = mutableListOf<File?>()
        dir.parentFile?.let {
            labels.add("..")
            targets.add(it)
        }
        entries.forEach {
            labels.add(if (it.isDirectory) "[DIR] ${it.name}" else "${it.name} (${it.length() / 1024} KB)")
            targets.add(it)
        }
        AlertDialog.Builder(this)
            .setTitle(dir.absolutePath)
            .setItems(labels.toTypedArray()) { _, which ->
                val chosen = targets[which] ?: return@setItems
                if (chosen.isDirectory) showBuiltinFileBrowser(chosen, onPickFile)
                else onPickFile(chosen)
            }
            .setNegativeButton(StormUiCatalog.t(currentLang, "cancel"), null)
            .show()
    }

    private fun copyUriAndUpload(uri: Uri) {
        uiScope.launch(Dispatchers.IO) {
            runCatching {
                var fileName = "upload.bin"
                contentResolver.query(uri, null, null, null, null)?.use { cursor ->
                    val nameIdx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                    if (nameIdx >= 0 && cursor.moveToFirst()) fileName = cursor.getString(nameIdx)
                }
                val safeName = PathUtils.sanitizeFileName(fileName)
                val temp = File(cacheDir, safeName)
                contentResolver.openInputStream(uri)?.use { input ->
                    FileOutputStream(temp).use { output -> input.copyTo(output) }
                }
                sessionClient.uploadFile(temp, currentRemotePath, deleteAfterUpload = true)
            }.onFailure { err ->
                withContext(Dispatchers.Main) {
                    Toast.makeText(this@MainActivity, err.message ?: "Error", Toast.LENGTH_SHORT).show()
                }
            }
        }
    }

    private fun showNewFolderDialog() {
        val input = EditText(this).apply { hint = StormUiCatalog.t(currentLang, "files_folder_hint") }
        AlertDialog.Builder(this)
            .setTitle(StormUiCatalog.t(currentLang, "files_new_folder"))
            .setView(input)
            .setPositiveButton(StormUiCatalog.t(currentLang, "ok")) { _, _ ->
                val name = input.text.toString().trim()
                if (name.isNotEmpty()) {
                    val target = PathUtils.joinRemotePath(currentRemotePath, name)
                    sessionClient.requestFileOperation(FileOpKind.CREATE_DIRECTORY, target)
                }
            }
            .setNegativeButton(StormUiCatalog.t(currentLang, "cancel"), null)
            .show()
    }

    private fun wireSessionCallbacks() {
        sessionClient.onStatus = { msg -> runOnUiThread { txtStatus.text = msg } }
        sessionClient.onFrame = { bmp: Bitmap ->
            runOnUiThread {
                val sizeChanged = bmp.width != lastFrameW || bmp.height != lastFrameH
                lastFrameW = bmp.width
                lastFrameH = bmp.height
                remoteImageView.setImageBitmap(bmp)
                if (sizeChanged) {
                    zoomScale = 1f
                    panX = 0f
                    panY = 0f
                    remoteImageView.post { applyViewerMatrix() }
                }
                if (tabViewer.visibility != View.VISIBLE) switchTab(1)
            }
        }
        sessionClient.onMonitors = { mons ->
            runOnUiThread {
                suppressMonitorSpinner = true
                currentMonitors = mons
                spinnerMonitors.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, mons.map { it.name })
                suppressMonitorSpinner = false
            }
        }
        sessionClient.onTelemetry = { t ->
            runOnUiThread {
                val sas = if (t.sasFingerprint.isNotBlank()) " | SAS: ${t.sasFingerprint}" else ""
                txtViewerHud.text = "${t.mode} | ${t.width}x${t.height} | ${"%.1f".format(t.fps)} FPS | ${t.rttMs} ms | ${"%.2f".format(t.mbps)} Mbps$sas"
            }
        }
        sessionClient.onClipboardText = { text ->
            runOnUiThread {
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                cm.setPrimaryClip(ClipData.newPlainText("STORM CONNECT", text))
            }
        }
        sessionClient.onFileOpResult = { _, msg ->
            runOnUiThread {
                Toast.makeText(this, msg, Toast.LENGTH_SHORT).show()
                sessionClient.requestFileList(currentRemotePath)
            }
        }
        sessionClient.onFileList = { path, entries ->
            runOnUiThread {
                val theme = StormUiCatalog.themes[currentThemeIdx.coerceIn(0, StormUiCatalog.themes.lastIndex)]
                val tfReg = StormUiCatalog.resolveTypeface(this, currentFontIdx, bold = false)
                val tfBold = StormUiCatalog.resolveTypeface(this, currentFontIdx, bold = true)
                currentRemotePath = path
                txtRemotePath.text = path.ifBlank { "/" }
                fileListLayout.removeAllViews()
                entries.forEach { entry ->
                    val btn = Button(this).apply {
                        text = if (entry.isDirectory) "[DIR] ${entry.name}" else "${entry.name} (${entry.sizeBytes / 1024} KB)"
                        isAllCaps = false
                        gravity = Gravity.START or Gravity.CENTER_VERTICAL
                        setPadding(dpInt(10), dpInt(6), dpInt(10), dpInt(6))
                        setTextColor(if (entry.isDirectory) StormUiCatalog.iconColor(theme, "amber") else theme.textPrimary)
                        typeface = if (entry.isDirectory) tfBold else tfReg
                        background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(theme.surface2, theme.bgSecondary)).apply {
                            setStroke(1, theme.facetTop)
                            cornerRadius = dp(7f)
                        }
                        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = dpInt(5) }
                        setOnClickListener {
                            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                            if (entry.isDirectory) sessionClient.requestFileList(entry.fullPath)
                            else sessionClient.requestDownload(entry.fullPath, entry.name)
                        }
                        setOnLongClickListener {
                            AlertDialog.Builder(this@MainActivity)
                                .setTitle(StormUiCatalog.t(currentLang, "files_delete"))
                                .setMessage("${StormUiCatalog.t(currentLang, "files_delete_confirm")}\n${entry.name}")
                                .setPositiveButton(StormUiCatalog.t(currentLang, "files_delete")) { _, _ ->
                                    sessionClient.requestFileOperation(FileOpKind.DELETE_PATH, entry.fullPath)
                                }
                                .setNegativeButton(StormUiCatalog.t(currentLang, "cancel"), null)
                                .show()
                            true
                        }
                    }
                    fileListLayout.addView(btn)
                }
            }
        }
        sessionClient.onTransferStatus = { s -> runOnUiThread { Toast.makeText(this, s, Toast.LENGTH_SHORT).show() } }
        sessionClient.onDisconnected = { reason ->
            runOnUiThread {
                txtStatus.text = "${StormUiCatalog.t(currentLang, "disconnected")}: $reason"
            }
        }
    }

    private fun renderLanDevices(devices: List<DiscoveredLanDevice>) {
        val theme = StormUiCatalog.themes[currentThemeIdx.coerceIn(0, StormUiCatalog.themes.lastIndex)]
        val accent = StormUiCatalog.accents[currentAccentIdx.coerceIn(0, StormUiCatalog.accents.lastIndex)]
        val tfBold = StormUiCatalog.resolveTypeface(this, currentFontIdx, bold = true)
        lanListLayout.removeAllViews()
        if (devices.isEmpty()) {
            lanListLayout.addView(TextView(this).apply {
                text = StormUiCatalog.t(currentLang, "lan_scanning")
                textSize = 12f
                setTextColor(theme.textSecondary)
            })
            return
        }
        devices.forEach { dev ->
            val btn = createVolumetricButton("${dev.hostName} (${dev.localIp}) - ${dev.osName}") {
                it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
                connectTo(dev.stormId)
            }.apply {
                setTextColor(Color.WHITE)
                typeface = tfBold
                background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(accent.btnTop, accent.btnBot)).apply {
                    setStroke(1, Color.argb(72, 255, 255, 255))
                    cornerRadius = dp(7f)
                }
            }
            lanListLayout.addView(btn)
        }
    }

    private fun connectTo(target: String) {
        if (target.isBlank()) return
        val relay = edtRelayUrl.text.toString().ifBlank { ProtocolConstants.DEFAULT_RELAY_URL }
        prefs.edit().putString("relay_url", relay).apply()
        sessionClient.connect(target, relay, lanManager.currentDevices()) { hostName, sasCode ->
            val def = CompletableDeferred<String?>()
            runOnUiThread {
                val input = EditText(this).apply { inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD }
                val msg = "${StormUiCatalog.t(currentLang, "auth_prompt")}\n${StormUiCatalog.t(currentLang, "sas_label")}: $sasCode"
                AlertDialog.Builder(this)
                    .setTitle("STORM CONNECT - $hostName")
                    .setMessage(msg)
                    .setView(input)
                    .setPositiveButton(StormUiCatalog.t(currentLang, "ok")) { _, _ -> def.complete(input.text.toString()) }
                    .setNegativeButton(StormUiCatalog.t(currentLang, "cancel")) { _, _ -> def.complete(null) }
                    .setOnCancelListener { def.complete(null) }
                    .show()
            }
            def.await()
        }
    }

    private fun openExternalUrl(url: String) {
        runCatching { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url))) }
    }

    private fun getInstalledVersionName(): String = runCatching {
        val pi = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            packageManager.getPackageInfo(packageName, PackageManager.PackageInfoFlags.of(0))
        } else {
            @Suppress("DEPRECATION")
            packageManager.getPackageInfo(packageName, 0)
        }
        pi.versionName ?: "1.5.0"
    }.getOrDefault("1.5.0")

    private fun compareVersions(a: String, b: String): Int {
        val pa = a.removePrefix("v").removePrefix("V").split('.').map { it.toIntOrNull() ?: 0 }
        val pb = b.removePrefix("v").removePrefix("V").split('.').map { it.toIntOrNull() ?: 0 }
        val n = maxOf(pa.size, pb.size)
        for (i in 0 until n) {
            val va = pa.getOrElse(i) { 0 }
            val vb = pb.getOrElse(i) { 0 }
            if (va != vb) return va.compareTo(vb)
        }
        return 0
    }

    private fun checkAndroidUpdates() {
        val installedVer = getInstalledVersionName()
        val endpoints = listOf(
            "https://stormgamesworld.ru/api/programs/releases?repo=STORM_CONNECT&latest=1",
            "https://api.github.com/repos/ReiKatari/STORM_CONNECT/releases/latest"
        )
        uiScope.launch(Dispatchers.IO) {
            var latest = installedVer
            var apkUrl: String? = null
            var apkName = "STORM_CONNECT_Update.apk"
            for (endpoint in endpoints) {
                val ok = runCatching {
                    val conn = (URL(endpoint).openConnection() as HttpURLConnection).apply {
                        connectTimeout = 6000
                        readTimeout = 6000
                        setRequestProperty("User-Agent", "STORM-CONNECT-Android/$installedVer")
                    }
                    try {
                        if (conn.responseCode !in 200..299) return@runCatching false
                        val json = JSONObject(conn.inputStream.bufferedReader().readText())
                        val rel = json.optJSONObject("release") ?: json
                        val rawVer = rel.optString("version", rel.optString("tag_name", installedVer)).trimStart('v', 'V')
                        if (rawVer.isNotBlank()) latest = rawVer
                        val assets = rel.optJSONArray("assets")
                        if (assets != null) {
                            for (i in 0 until assets.length()) {
                                val a = assets.getJSONObject(i)
                                val name = a.optString("name", "")
                                if (name.endsWith(".apk", ignoreCase = true)) {
                                    apkName = PathUtils.sanitizeFileName(name)
                                    apkUrl = a.optString("browser_download_url", a.optString("downloadUrl", "")).ifBlank { null }
                                    break
                                }
                            }
                        }
                        true
                    } finally {
                        conn.disconnect()
                    }
                }.getOrDefault(false)
                if (ok) break
            }

            withContext(Dispatchers.Main) {
                if (compareVersions(latest, installedVer) > 0 && apkUrl != null) {
                    AlertDialog.Builder(this@MainActivity)
                        .setTitle(StormUiCatalog.t(currentLang, "update_available"))
                        .setMessage("$installedVer -> $latest")
                        .setPositiveButton(StormUiCatalog.t(currentLang, "update")) { _, _ ->
                            downloadAndInstallApk(apkUrl!!, apkName)
                        }
                        .setNegativeButton(StormUiCatalog.t(currentLang, "later"), null)
                        .show()
                } else {
                    Toast.makeText(
                        this@MainActivity,
                        "${StormUiCatalog.t(currentLang, "up_to_date")} ($installedVer)",
                        Toast.LENGTH_LONG
                    ).show()
                }
            }
        }
    }

    private fun downloadAndInstallApk(url: String, fileName: String) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !packageManager.canRequestPackageInstalls()) {
            val permIntent = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName"))
            runCatching { startActivity(permIntent) }
            Toast.makeText(this, StormUiCatalog.t(currentLang, "update_available"), Toast.LENGTH_LONG).show()
            return
        }
        Toast.makeText(this, StormUiCatalog.t(currentLang, "downloading_update"), Toast.LENGTH_SHORT).show()
        uiScope.launch(Dispatchers.IO) {
            runCatching {
                updatesDir.mkdirs()
                // Prune stale APKs before downloading fresh update
                updatesDir.listFiles()?.filter { it.extension.equals("apk", ignoreCase = true) }?.forEach { it.delete() }
                val dst = File(updatesDir, fileName)
                val conn = (URL(url).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 10_000
                    readTimeout = 30_000
                    instanceFollowRedirects = true
                }
                try {
                    if (conn.responseCode !in 200..299) error("HTTP ${conn.responseCode}")
                    conn.inputStream.use { input -> FileOutputStream(dst).use { output -> input.copyTo(output) } }
                } finally {
                    conn.disconnect()
                }
                val header = ByteArray(4)
                val read = FileInputStream(dst).use { it.read(header) }
                val isZip = read == 4 && header[0] == 0x50.toByte() && header[1] == 0x4B.toByte() && header[2] == 0x03.toByte() && header[3] == 0x04.toByte()
                if (!isZip || dst.length() < 65_536L) {
                    dst.delete()
                    error("Invalid APK archive")
                }
                withContext(Dispatchers.Main) {
                    val apkUri = FileProvider.getUriForFile(this@MainActivity, "$packageName.fileprovider", dst)
                    val intent = Intent(Intent.ACTION_VIEW).apply {
                        setDataAndType(apkUri, "application/vnd.android.package-archive")
                        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
                    }
                    startActivity(intent)
                }
            }.onFailure { err ->
                withContext(Dispatchers.Main) {
                    Toast.makeText(this@MainActivity, err.message ?: "Update failed", Toast.LENGTH_LONG).show()
                }
            }
        }
    }

    override fun onDestroy() {
        uiScope.cancel()
        lanManager.stop()
        sessionClient.destroy()
        super.onDestroy()
    }
}
