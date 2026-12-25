package com.storm.connect

import android.Manifest
import android.app.Activity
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
import android.text.InputType
import android.view.Gravity
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.view.ViewGroup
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
    private var myStormId = ""
    private var audioEnabled = true
    private var storageIsPublicRoot = false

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
    private lateinit var btnViewerClip: Button
    private lateinit var btnViewerAudio: Button
    private lateinit var btnDisc: Button
    private lateinit var txtViewerHud: TextView
    private lateinit var remoteImageView: ImageView

    // Files controls
    private lateinit var txtRemotePath: TextView
    private lateinit var btnFilesUp: Button
    private lateinit var btnFilesRefresh: Button
    private lateinit var btnFilesUpload: Button
    private lateinit var btnFilesNewFolder: Button
    private lateinit var fileListLayout: LinearLayout

    // Settings sub-tabs & controls
    private val subTabBtns = mutableListOf<Button>()
    private lateinit var paneAppearance: LinearLayout
    private lateinit var paneNetwork: LinearLayout
    private lateinit var paneGuide: LinearLayout
    private lateinit var paneAbout: LinearLayout
    private lateinit var lblLang: TextView
    private lateinit var lblTheme: TextView
    private lateinit var lblAccent: TextView
    private lateinit var lblFont: TextView
    private lateinit var spLang: Spinner
    private lateinit var lblRelay: TextView
    private lateinit var edtRelayUrl: EditText
    private lateinit var txtGuideBody: TextView
    private lateinit var txtAboutDesc: TextView
    private lateinit var btnAboutCheckUpdates: Button
    private lateinit var kpiLabels: MutableList<TextView>
    private lateinit var kpiValMode: TextView
    private lateinit var txtAckTitle: TextView
    private lateinit var txtAckBody: TextView
    private lateinit var btnSettingsCheckUpdates: Button

    private var lastLanDevices: List<DiscoveredLanDevice> = emptyList()
    private var currentMonitors: List<RemoteMonitor> = emptyList()
    private var currentRemotePath = ""
    private var zoomScale = 1f
    private lateinit var scaleDetector: ScaleGestureDetector
    private var suppressLangSpinner = false

    private val filePickerLauncher = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { res ->
        if (res.resultCode == Activity.RESULT_OK) {
            res.data?.data?.let { uri -> copyUriAndUpload(uri) }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        prefs = getSharedPreferences("storm_connect_prefs", MODE_PRIVATE)
        myStormId = prefs.getString("storm_id", null) ?: run {
            val id = "${Random.nextInt(100, 1000)}${Random.nextInt(100, 1000)}${Random.nextInt(100, 1000)}"
            prefs.edit().putString("storm_id", id).apply()
            id
        }
        configuredLang = prefs.getString("lang", "auto") ?: "auto"
        currentLang = StormUiCatalog.resolveLanguage(configuredLang)
        currentThemeIdx = prefs.getInt("theme_idx", 0)
        currentAccentIdx = prefs.getInt("accent_idx", 0)
        currentFontIdx = prefs.getInt("font_idx", 0)

        resolveAndInitStorageDirs()
        ensureStormRootStorageAndPermissions()
        enablePhoneGameBoosterIntegration()

        lanManager = LanDiscoveryManager(myStormId)
        sessionClient = RemoteSessionClient(myStormId, downloadsDir)
        wireSessionCallbacks()

        buildUi()
        applyWindowInsets()
        applyThemeAndLocale()

        lanManager.start { devices ->
            runOnUiThread {
                lastLanDevices = devices
                renderLanDevices(devices)
            }
        }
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

    private fun ensureDirWritable(dir: File): Boolean {
        return runCatching {
            if (!dir.exists()) dir.mkdirs()
            dir.exists() && dir.canWrite()
        }.getOrDefault(false)
    }

    private fun ensureStormRootStorageAndPermissions() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            if (!Environment.isExternalStorageManager()) {
                val intent = Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:$packageName"))
                runCatching { startActivity(intent) }.onFailure {
                    runCatching { startActivity(Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION)) }
                }
            }
        } else {
            val granted = ContextCompat.checkSelfPermission(this, Manifest.permission.WRITE_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED
            if (!granted) {
                ActivityCompat.requestPermissions(this, arrayOf(Manifest.permission.READ_EXTERNAL_STORAGE, Manifest.permission.WRITE_EXTERNAL_STORAGE), 1001)
            }
        }

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
                ActivityCompat.requestPermissions(this, arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1002)
            }
        }
    }

    private fun enablePhoneGameBoosterIntegration() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            display?.supportedModes?.maxByOrNull { it.refreshRate }?.let { maxMode ->
                window.attributes = window.attributes.apply {
                    preferredDisplayModeId = maxMode.modeId
                }
            }
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            runCatching {
                val gm = getSystemService(GameManager::class.java)
                gm?.setGameState(GameState(false, GameState.MODE_GAMEPLAY_UNINTERRUPTIBLE))
            }
        }
    }

    private fun applyWindowInsets() {
        ViewCompat.setOnApplyWindowInsetsListener(rootLayout) { _, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            headerLayout.setPadding(36 + bars.left, 24 + bars.top, 36 + bars.right, 20)
            navBar.setPadding(16 + bars.left, 10, 16 + bars.right, 16 + bars.bottom)
            insets
        }
    }

    private fun buildUi() {
        kpiLabels = mutableListOf()
        rootLayout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

        // Header
        headerLayout = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(36, 28, 36, 20)
        }
        val titleRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        val logo = ImageView(this).apply {
            setImageResource(R.mipmap.ic_launcher)
            layoutParams = LinearLayout.LayoutParams(96, 96).apply { marginEnd = 24 }
        }
        val titleCol = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val txtTitle = TextView(this).apply {
            text = "STORM CONNECT"
            textSize = 20f
            setTypeface(null, Typeface.BOLD)
        }
        txtSubtitle = TextView(this).apply { textSize = 12f }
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
            setPadding(32, 24, 32, 24)
        }

        val idCard = createCard()
        lblMyId = TextView(this).apply { textSize = 11f }
        txtMyIdValue = TextView(this).apply {
            text = "${myStormId.substring(0, 3)} ${myStormId.substring(3, 6)} ${myStormId.substring(6, 9)}"
            textDirection = View.TEXT_DIRECTION_LTR
            textSize = 28f
            setTypeface(null, Typeface.BOLD)
        }
        idCard.addView(lblMyId)
        idCard.addView(txtMyIdValue)
        dashStack.addView(idCard)

        val connCard = createCard()
        edtTarget = EditText(this).apply {
            textDirection = View.TEXT_DIRECTION_LTR
            setPadding(24, 24, 24, 24)
        }
        btnConnect = createVolumetricButton("") {
            it.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
            connectTo(edtTarget.text.toString())
        }
        txtStatus = TextView(this).apply {
            textSize = 12f
            setPadding(0, 14, 0, 0)
        }
        connCard.addView(edtTarget)
        connCard.addView(btnConnect)
        connCard.addView(txtStatus)
        dashStack.addView(connCard)

        val lanCard = createCard()
        lblLan = TextView(this).apply { textSize = 12f }
        lanListLayout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        lanCard.addView(lblLan)
        lanCard.addView(lanListLayout)
        dashStack.addView(lanCard)

        tabDashboard.addView(dashStack)
        bodyContainer.addView(tabDashboard)

        // 2. Remote Viewer Tab (always LTR for coordinates)
        tabViewer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutDirection = View.LAYOUT_DIRECTION_LTR
            visibility = View.GONE
            setPadding(16, 12, 16, 12)
        }
        val viewerBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        spinnerMonitors = Spinner(this).apply {
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                override fun onItemSelected(parent: AdapterView<*>?, view: View?, pos: Int, id: Long) {
                    currentMonitors.getOrNull(pos)?.let { sessionClient.selectMonitor(it.index) }
                }
                override fun onNothingSelected(parent: AdapterView<*>?) {}
            }
        }
        btnDisc = createSmallButton("") {
            sessionClient.disconnect()
            switchTab(0)
        }
        viewerBar.addView(spinnerMonitors)
        viewerBar.addView(btnDisc)

        val viewerActionsBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            setPadding(0, 8, 0, 4)
        }
        btnViewerActions = createSmallButton("") { showSystemActionsMenu() }
        btnViewerClip = createSmallButton("") { sendLocalClipboardToRemote() }
        btnViewerAudio = createSmallButton("") {
            audioEnabled = !audioEnabled
            sessionClient.setAudioEnabled(audioEnabled)
            updateAudioBtnLabel()
        }
        viewerActionsBar.addView(btnViewerActions)
        viewerActionsBar.addView(btnViewerClip)
        viewerActionsBar.addView(btnViewerAudio)

        txtViewerHud = TextView(this).apply { textSize = 11.5f; setPadding(4, 6, 4, 8) }
        remoteImageView = ImageView(this).apply {
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f)
            scaleType = ImageView.ScaleType.FIT_CENTER
            setBackgroundColor(Color.BLACK)
        }
        scaleDetector = ScaleGestureDetector(this, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
            override fun onScale(detector: ScaleGestureDetector): Boolean {
                zoomScale = (zoomScale * detector.scaleFactor).coerceIn(1f, 4f)
                remoteImageView.scaleX = zoomScale
                remoteImageView.scaleY = zoomScale
                return true
            }
        })
        remoteImageView.setOnTouchListener { v, ev ->
            scaleDetector.onTouchEvent(ev)
            if (ev.pointerCount == 1 && !scaleDetector.isInProgress) {
                mapTouchToNormalizedVideo(v as ImageView, ev.x, ev.y)?.let { (nx, ny) ->
                    when (ev.actionMasked) {
                        MotionEvent.ACTION_DOWN -> sessionClient.sendMouse(nx, ny, 1, 1)
                        MotionEvent.ACTION_MOVE -> sessionClient.sendMouse(nx, ny, 0, 0)
                        MotionEvent.ACTION_UP -> sessionClient.sendMouse(nx, ny, 1, 2)
                    }
                }
            }
            true
        }
        tabViewer.addView(viewerBar)
        tabViewer.addView(viewerActionsBar)
        tabViewer.addView(txtViewerHud)
        tabViewer.addView(remoteImageView)
        bodyContainer.addView(tabViewer)

        // 3. Files Tab
        tabFiles = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            visibility = View.GONE
            setPadding(24, 16, 24, 16)
        }
        txtRemotePath = TextView(this).apply {
            text = "/"
            textDirection = View.TEXT_DIRECTION_LTR
            textSize = 13f
            setPadding(0, 0, 0, 10)
        }
        val fileBtnRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        btnFilesUp = createSmallButton("") {
            val parent = PathUtils.computeParentRemotePath(currentRemotePath)
            sessionClient.requestFileList(parent)
        }
        btnFilesRefresh = createSmallButton("") {
            sessionClient.requestFileList(currentRemotePath)
        }
        btnFilesUpload = createSmallButton("") { launchUploadPickerWithFallback() }
        btnFilesNewFolder = createSmallButton("") { showNewFolderDialog() }
        fileBtnRow.addView(btnFilesUp)
        fileBtnRow.addView(btnFilesRefresh)
        fileBtnRow.addView(btnFilesUpload)
        fileBtnRow.addView(btnFilesNewFolder)

        val fileScroll = ScrollView(this).apply {
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f).apply { topMargin = 12 }
        }
        fileListLayout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        fileScroll.addView(fileListLayout)
        tabFiles.addView(txtRemotePath)
        tabFiles.addView(fileBtnRow)
        tabFiles.addView(fileScroll)
        bodyContainer.addView(tabFiles)

        // 4. Settings Tab with Sub-Tabs: Appearance, Network, Guide, Canonical 3-Block About
        tabSettings = ScrollView(this).apply { visibility = View.GONE }
        val setStack = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(28, 20, 28, 24)
        }
        val subBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = 16 }
        }
        subTabBtns.clear()
        repeat(4) { idx ->
            val b = Button(this).apply {
                isAllCaps = false
                textSize = 12f
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = if (idx < 3) 8 else 0 }
                setOnClickListener { switchSettingsSubTab(idx) }
            }
            subTabBtns.add(b)
            subBar.addView(b)
        }
        setStack.addView(subBar)

        // Sub-pane 0: Appearance
        paneAppearance = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val (langLbl, langSp) = createLabeledSpinner(buildLanguageOptions(), findSelectedLangIndex()) { idx ->
            configuredLang = if (idx == 0) "auto" else StormUiCatalog.languages[idx - 1].first
            currentLang = StormUiCatalog.resolveLanguage(configuredLang)
            prefs.edit().putString("lang", configuredLang).apply()
            applyThemeAndLocale()
        }
        lblLang = langLbl
        spLang = langSp
        paneAppearance.addView(wrapColumn(lblLang, spLang))

        val (thLbl, thSp) = createLabeledSpinner(StormUiCatalog.themes.map { it.name }, currentThemeIdx) { idx ->
            currentThemeIdx = idx
            prefs.edit().putInt("theme_idx", idx).apply()
            applyThemeAndLocale()
        }
        lblTheme = thLbl
        paneAppearance.addView(wrapColumn(lblTheme, thSp))

        val (acLbl, acSp) = createLabeledSpinner(StormUiCatalog.accents.map { it.name }, currentAccentIdx) { idx ->
            currentAccentIdx = idx
            prefs.edit().putInt("accent_idx", idx).apply()
            applyThemeAndLocale()
        }
        lblAccent = acLbl
        paneAppearance.addView(wrapColumn(lblAccent, acSp))

        val (fnLbl, fnSp) = createLabeledSpinner(StormUiCatalog.fonts.map { it.name }, currentFontIdx) { idx ->
            currentFontIdx = idx
            prefs.edit().putInt("font_idx", idx).apply()
            applyThemeAndLocale()
        }
        lblFont = fnLbl
        paneAppearance.addView(wrapColumn(lblFont, fnSp))

        btnSettingsCheckUpdates = createVolumetricButton("") { checkAndroidUpdates() }
        paneAppearance.addView(btnSettingsCheckUpdates)
        setStack.addView(paneAppearance)

        // Sub-pane 1: Network
        paneNetwork = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        lblRelay = TextView(this).apply { textSize = 12f }
        edtRelayUrl = EditText(this).apply {
            textDirection = View.TEXT_DIRECTION_LTR
            setText(prefs.getString("relay_url", ProtocolConstants.DEFAULT_RELAY_URL))
        }
        val netCard = createCard()
        netCard.addView(lblRelay)
        netCard.addView(edtRelayUrl)
        paneNetwork.addView(netCard)
        setStack.addView(paneNetwork)

        // Sub-pane 2: Guide
        paneGuide = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        val guideCard = createCard()
        txtGuideBody = TextView(this).apply { textSize = 13f; setLineSpacing(6f, 1.15f) }
        guideCard.addView(txtGuideBody)
        paneGuide.addView(guideCard)
        setStack.addView(paneGuide)

        // Sub-pane 3: Canonical 3-block About (Hero + 3x2 KPI + Acknowledgments)
        paneAbout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        val ver = getInstalledVersionName()

        val heroCard = createCard()
        val heroRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.TOP }
        val heroIcon = ImageView(this).apply {
            setImageResource(R.mipmap.ic_launcher)
            val sz = (64 * resources.displayMetrics.density).toInt()
            layoutParams = LinearLayout.LayoutParams(sz, sz).apply { marginEnd = 24 }
        }
        val heroCol = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        }
        heroCol.addView(TextView(this).apply { text = "STORM CONNECT"; textSize = 20f; setTypeface(null, Typeface.BOLD) })
        heroCol.addView(TextView(this).apply { text = ver; textSize = 13f })
        txtAboutDesc = TextView(this).apply { textSize = 12.5f; setPadding(0, 6, 0, 12) }
        heroCol.addView(txtAboutDesc)
        heroRow.addView(heroIcon)
        heroRow.addView(heroCol)
        heroCard.addView(heroRow)

        val heroBtnRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        btnAboutCheckUpdates = createSmallButton("") { checkAndroidUpdates() }
        val btnSgw = createSmallButton("STORM GAMES WORLD") { openExternalUrl("https://stormgamesworld.ru/programs?repo=STORM_CONNECT") }
        val btnGh = createSmallButton("GitHub") { openExternalUrl("https://github.com/ReiKatari/STORM_CONNECT") }
        heroBtnRow.addView(btnAboutCheckUpdates)
        heroBtnRow.addView(btnSgw)
        heroBtnRow.addView(btnGh)
        heroCard.addView(heroBtnRow)
        paneAbout.addView(heroCard)

        val kpiGrid = GridLayout(this).apply {
            columnCount = 3
            rowCount = 2
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = 16 }
        }
        val kpiValues = listOf(ver, "Android", "SCON E2EE", "APK", "WSS Mesh", "Client")
        repeat(6) { i ->
            val tile = createCard().apply {
                setPadding(18, 14, 18, 14)
                layoutParams = GridLayout.LayoutParams().apply {
                    width = 0
                    columnSpec = GridLayout.spec(i % 3, 1f)
                    rowSpec = GridLayout.spec(i / 3)
                    setMargins(6, 6, 6, 6)
                }
            }
            val l = TextView(this).apply { textSize = 11f }
            val v = TextView(this).apply { text = kpiValues[i]; textSize = 14f; setTypeface(null, Typeface.BOLD) }
            kpiLabels.add(l)
            if (i == 3) kpiValMode = v
            tile.addView(l)
            tile.addView(v)
            kpiGrid.addView(tile)
        }
        paneAbout.addView(kpiGrid)

        val ackCard = createCard()
        txtAckTitle = TextView(this).apply { textSize = 13.5f; setTypeface(null, Typeface.BOLD) }
        txtAckBody = TextView(this).apply { textSize = 12f; setPadding(0, 6, 0, 0) }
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
            setPadding(16, 12, 16, 18)
        }
        navButtons.clear()
        repeat(4) { idx ->
            val btn = Button(this).apply {
                isAllCaps = false
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = if (idx < 3) 8 else 0 }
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

    private fun buildLanguageOptions(): List<String> {
        val osCode = StormUiCatalog.detectSystemLanguage()
        val autoLabel = "${StormUiCatalog.t(currentLang, "lbl_auto_os")} - ${StormUiCatalog.getEndonym(osCode)}"
        return listOf(autoLabel) + StormUiCatalog.languages.map { it.second }
    }

    private fun findSelectedLangIndex(): Int {
        if (configuredLang.equals("auto", ignoreCase = true)) return 0
        val idx = StormUiCatalog.languages.indexOfFirst { it.first.equals(configuredLang, ignoreCase = true) }
        return if (idx >= 0) idx + 1 else 0
    }

    private fun switchTab(idx: Int) {
        tabDashboard.visibility = if (idx == 0) View.VISIBLE else View.GONE
        tabViewer.visibility = if (idx == 1) View.VISIBLE else View.GONE
        tabFiles.visibility = if (idx == 2) View.VISIBLE else View.GONE
        tabSettings.visibility = if (idx == 3) View.VISIBLE else View.GONE
    }

    private fun switchSettingsSubTab(idx: Int) {
        paneAppearance.visibility = if (idx == 0) View.VISIBLE else View.GONE
        paneNetwork.visibility = if (idx == 1) View.VISIBLE else View.GONE
        paneGuide.visibility = if (idx == 2) View.VISIBLE else View.GONE
        paneAbout.visibility = if (idx == 3) View.VISIBLE else View.GONE
    }

    private fun applyThemeAndLocale() {
        fun t(k: String) = StormUiCatalog.t(currentLang, k)
        val theme = StormUiCatalog.themes[currentThemeIdx.coerceIn(0, StormUiCatalog.themes.lastIndex)]
        val accent = StormUiCatalog.accents[currentAccentIdx.coerceIn(0, StormUiCatalog.accents.lastIndex)]
        val tf = StormUiCatalog.resolveTypeface(this, currentFontIdx)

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
        btnViewerClip.text = t("clipboard")
        updateAudioBtnLabel()

        btnFilesUp.text = t("files_up")
        btnFilesRefresh.text = t("files_refresh")
        btnFilesUpload.text = t("files_upload")
        btnFilesNewFolder.text = t("files_new_folder")

        val subLabels = listOf(t("sub_appearance"), t("sub_network"), t("sub_guide"), t("sub_about"))
        subTabBtns.forEachIndexed { i, b -> b.text = subLabels[i] }

        lblLang.text = t("lbl_language")
        lblTheme.text = t("lbl_theme")
        lblAccent.text = t("lbl_accent")
        lblFont.text = t("lbl_font")
        suppressLangSpinner = true
        spLang.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, buildLanguageOptions())
        spLang.setSelection(findSelectedLangIndex(), false)
        suppressLangSpinner = false

        lblRelay.text = t("relay_url")
        txtGuideBody.text = t("guide_body")
        txtAboutDesc.text = t("about_desc")
        btnAboutCheckUpdates.text = t("check_updates")
        btnSettingsCheckUpdates.text = t("check_updates")
        val kKeys = listOf("kpi_version", "kpi_platform", "kpi_protocol", "kpi_mode", "kpi_engine", "kpi_access")
        kpiLabels.forEachIndexed { i, tv -> tv.text = t(kKeys[i]) }
        kpiValMode.text = if (storageIsPublicRoot) "Public Root" else "App Storage"
        txtAckTitle.text = t("ack_title")
        txtAckBody.text = t("ack_body")

        val navLabels = listOf(t("nav_connect"), t("nav_viewer"), t("nav_files"), t("nav_settings"))
        navButtons.forEachIndexed { i, b -> b.text = navLabels[i] }

        txtSubtitle.setTextColor(theme.textSecondary)
        txtMyIdValue.setTextColor(accent.primary)
        txtStatus.setTextColor(theme.textSecondary)

        applyStyleRecursive(rootLayout, theme.textPrimary, theme.textSecondary, accent.primary, accent.secondary, tf)
        renderLanDevices(lastLanDevices)
    }

    private fun updateAudioBtnLabel() {
        btnViewerAudio.text = StormUiCatalog.t(currentLang, if (audioEnabled) "audio_on" else "audio_off")
    }

    private fun applyStyleRecursive(v: View, fg: Int, sec: Int, accent: Int, accent2: Int, tf: Typeface) {
        when (v) {
            is EditText -> {
                v.setTextColor(fg)
                v.setHintTextColor(sec)
                v.typeface = tf
            }
            is Button -> {
                v.setTextColor(Color.WHITE)
                v.typeface = tf
                v.background = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(accent, accent2)).apply {
                    cornerRadius = 20f
                }
            }
            is TextView -> {
                if (v !== txtMyIdValue && v !== txtSubtitle && v !== txtStatus) v.setTextColor(fg)
                v.typeface = tf
            }
            is ViewGroup -> {
                for (i in 0 until v.childCount) applyStyleRecursive(v.getChildAt(i), fg, sec, accent, accent2, tf)
            }
        }
    }

    private fun createCard(): LinearLayout {
        val theme = StormUiCatalog.themes[currentThemeIdx.coerceIn(0, StormUiCatalog.themes.lastIndex)]
        return LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(28, 24, 28, 24)
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = 20 }
            background = GradientDrawable().apply {
                setColor(theme.cardBg)
                setStroke(2, theme.cardBorder)
                cornerRadius = 24f
            }
        }
    }

    private fun createVolumetricButton(label: String, onClick: (View) -> Unit): Button = Button(this).apply {
        text = label
        isAllCaps = false
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { topMargin = 12 }
        setOnClickListener(onClick)
    }

    private fun createSmallButton(label: String, onClick: (View) -> Unit): Button = Button(this).apply {
        text = label
        isAllCaps = false
        textSize = 11.5f
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { marginEnd = 8 }
        setOnClickListener(onClick)
    }

    private fun wrapColumn(label: TextView, view: View): LinearLayout = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = 14 }
        addView(label)
        addView(view)
    }

    private fun createLabeledSpinner(items: List<String>, selected: Int, onPick: (Int) -> Unit): Pair<TextView, Spinner> {
        val lbl = TextView(this).apply { textSize = 12f }
        val sp = Spinner(this).apply {
            adapter = ArrayAdapter(this@MainActivity, android.R.layout.simple_spinner_dropdown_item, items)
            setSelection(selected, false)
            onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                var init = true
                override fun onItemSelected(p: AdapterView<*>?, v: View?, pos: Int, id: Long) {
                    if (init) { init = false; return }
                    if (suppressLangSpinner && this@apply === spLang) return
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

    // Law 67 No-SAF resilient upload picker: ACTION_OPEN_DOCUMENT -> ACTION_GET_CONTENT -> built-in file browser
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

    private fun showBuiltinFolderBrowser(dir: File, onPickFolder: (File) -> Unit) {
        val subDirs = dir.listFiles()?.filter { it.isDirectory }?.sortedBy { it.name.lowercase() } ?: emptyList()
        val labels = mutableListOf<String>("[OK] ${dir.name}")
        val targets = mutableListOf<File?>(null)
        dir.parentFile?.let {
            labels.add("..")
            targets.add(it)
        }
        subDirs.forEach {
            labels.add("[DIR] ${it.name}")
            targets.add(it)
        }
        AlertDialog.Builder(this)
            .setTitle(dir.absolutePath)
            .setItems(labels.toTypedArray()) { _, which ->
                val chosen = targets[which]
                if (chosen == null) onPickFolder(dir)
                else showBuiltinFolderBrowser(chosen, onPickFolder)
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
                sessionClient.uploadFile(temp, currentRemotePath)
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
                remoteImageView.setImageBitmap(bmp)
                if (tabViewer.visibility != View.VISIBLE) switchTab(1)
            }
        }
        sessionClient.onMonitors = { mons ->
            runOnUiThread {
                currentMonitors = mons
                spinnerMonitors.adapter = ArrayAdapter(this, android.R.layout.simple_spinner_dropdown_item, mons.map { it.name })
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
                currentRemotePath = path
                txtRemotePath.text = path.ifBlank { "/" }
                fileListLayout.removeAllViews()
                entries.forEach { entry ->
                    val btn = Button(this).apply {
                        text = if (entry.isDirectory) "[DIR] ${entry.name}" else "${entry.name} (${entry.sizeBytes / 1024} KB)"
                        isAllCaps = false
                        setOnClickListener {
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
        lanListLayout.removeAllViews()
        if (devices.isEmpty()) {
            lanListLayout.addView(TextView(this).apply {
                text = StormUiCatalog.t(currentLang, "lan_scanning")
                textSize = 12f
            })
            return
        }
        devices.forEach { dev ->
            val btn = createVolumetricButton("${dev.hostName} (${dev.localIp}) - ${dev.osName}") {
                connectTo(dev.stormId)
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
        packageManager.getPackageInfo(packageName, 0).versionName ?: "1.4.0"
    }.getOrDefault("1.4.0")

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
                        setRequestProperty("User-Agent", "STORM-CONNECT-Android/1.4")
                    }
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
        Toast.makeText(this, StormUiCatalog.t(currentLang, "downloading_update"), Toast.LENGTH_SHORT).show()
        uiScope.launch(Dispatchers.IO) {
            runCatching {
                updatesDir.mkdirs()
                val dst = File(updatesDir, fileName)
                val conn = (URL(url).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 10_000
                    readTimeout = 30_000
                    instanceFollowRedirects = true
                }
                conn.inputStream.use { input -> FileOutputStream(dst).use { output -> input.copyTo(output) } }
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
