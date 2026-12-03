package com.phynex.hyperdesk

import android.annotation.SuppressLint
import android.app.Activity
import android.app.ActivityManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ComponentName
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.BatteryManager
import android.os.SystemClock
import android.os.Bundle
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.text.format.DateFormat
import android.util.Log
import android.view.KeyEvent
import android.view.View
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import android.webkit.JavascriptInterface
import android.webkit.ConsoleMessage
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebChromeClient
import android.webkit.PermissionRequest
import android.webkit.WebViewClient
import android.webkit.ValueCallback
import android.net.Uri
import android.hardware.biometrics.BiometricPrompt
import android.os.CancellationSignal
import androidx.webkit.WebViewAssetLoader
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import org.json.JSONObject

/**
 * Full-screen desk panel. The UI is plain HTML/JS bundled in assets/www.
 * The UI calls "/agent/..." URLs; they are intercepted here and forwarded to the PhoneBox agent on the PC,
 * over USB (adb reverse) or, once paired, over Wi-Fi / Tailscale (see AgentLink). The WebView itself therefore
 * never makes local-network requests (no CORS, mixed-content or local-network-access issues).
 */
class MainActivity : Activity(), SensorEventListener {

    private lateinit var web: WebView
    private lateinit var link: AgentLink
    private lateinit var stream: AgentStream
    @Volatile private var volumeKeysFlipPages = true
    private val sensors by lazy { getSystemService(SensorManager::class.java) }
    private var lastLux = -1f
    private var lastLuxAt = 0L
    private var near: Boolean? = null

    private var filePathCallback: ValueCallback<Array<Uri>>? = null
    private val FILE_CHOOSER_REQUEST = 1001
    private val SCAN_QR_REQUEST = 1002
    private var cancelSignal: CancellationSignal? = null
    private var wifiCallback: android.net.ConnectivityManager.NetworkCallback? = null

    private val NOTIF_CHANNEL_ID = "hyperdesk_connection"
    private val FILE_NOTIF_CHANNEL_ID = "hyperdesk_files"
    private val NOTIF_ID = 1001
    private val FILE_NOTIF_ID = 1002
    private var connectedSince = 0L
    private val inputExecutor = java.util.concurrent.Executors.newSingleThreadExecutor()
    private val pendingMoveLock = Any()
    private var pendingDx = 0f
    private var pendingDy = 0f
    private var pendingMoveSpeed = 1f
    @Volatile private var moveScheduled = false
    @Volatile private var lastClipHash = ""
    @Volatile private var ignoreNextClipAt = 0L
    private var clipListener: android.content.ClipboardManager.OnPrimaryClipChangedListener? = null

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val name = "HyperDesk Connection Status"
            val desc = "Shows active connection between HyperDesk and your PC"
            val importance = NotificationManager.IMPORTANCE_LOW
            val channel = NotificationChannel(NOTIF_CHANNEL_ID, name, importance).apply {
                description = desc
                setShowBadge(false)
            }
            val nm = getSystemService(NotificationManager::class.java)
            nm?.createNotificationChannel(channel)
        }
    }

    fun showConnectedNotification(pcName: String) {
        if (connectedSince == 0L) connectedSince = System.currentTimeMillis()
        createNotificationChannel()

        val manageIntent = Intent(this, MainActivity::class.java).apply {
            flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
        }
        val managePending = PendingIntent.getActivity(
            this, 0, manageIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )

        val disconnectIntent = Intent(this, MainActivity::class.java).apply {
            action = "DISCONNECT"
            flags = Intent.FLAG_ACTIVITY_SINGLE_TOP
        }
        val disconnectPending = PendingIntent.getActivity(
            this, 1, disconnectIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )

        val targetPc = if (pcName.isNotBlank()) pcName else "Prem"
        val builder = Notification.Builder(this, NOTIF_CHANNEL_ID)
            .setSmallIcon(R.mipmap.ic_launcher)
            .setContentTitle("Your devices are connected.")
            .setContentText("Connected to $targetPc.")
            .setSubText("HyperDesk")
            .setOngoing(true)
            .setWhen(connectedSince)
            .setShowWhen(true)
            .setContentIntent(managePending)
            .addAction(
                Notification.Action.Builder(null, "Manage", managePending).build()
            )
            .addAction(
                Notification.Action.Builder(null, "Disconnect", disconnectPending).build()
            )

        val nm = getSystemService(NotificationManager::class.java)
        nm?.notify(NOTIF_ID, builder.build())
    }

    fun showFileSentNotification(fileNames: String, pcName: String) {
        try {
            val nm = getSystemService(NotificationManager::class.java) ?: return
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                val channel = NotificationChannel(
                    FILE_NOTIF_CHANNEL_ID,
                    "HyperDesk File Transfers",
                    NotificationManager.IMPORTANCE_HIGH
                ).apply {
                    description = "Notifies when files are sent from your phone to your PC"
                }
                nm.createNotificationChannel(channel)
            }
            val targetPc = if (pcName.isNotBlank()) pcName else "PC"
            val builder = Notification.Builder(this, FILE_NOTIF_CHANNEL_ID)
                .setSmallIcon(R.mipmap.ic_launcher)
                .setContentTitle("File sent successfully")
                .setContentText("$fileNames has been sent to $targetPc")
                .setSubText("HyperDesk")
                .setAutoCancel(true)
            nm.notify(FILE_NOTIF_ID + (System.currentTimeMillis() % 100).toInt(), builder.build())
        } catch (_: Exception) {}
    }

    fun hideConnectedNotification() {
        connectedSince = 0L
        val nm = getSystemService(NotificationManager::class.java)
        nm?.cancel(NOTIF_ID)
    }

    override fun onNewIntent(intent: Intent?) {
        super.onNewIntent(intent)
        if (intent?.action == "DISCONNECT") {
            runOnUiThread {
                hideConnectedNotification()
                web.evaluateJavascript("window.onDisconnectedAction && window.onDisconnectedAction()", null)
            }
        }
    }

    override fun onDestroy() {
        hideConnectedNotification()
        super.onDestroy()
    }

    private val assetLoader by lazy {
        WebViewAssetLoader.Builder()
            .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(this))
            .build()
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        link = AgentLink(this)
        stream = AgentStream(link) { event, data ->
            val js = "window.onAgentStream && window.onAgentStream(${JSONObject.quote(event)}, ${JSONObject.quote(data)})"
            runOnUiThread { web.evaluateJavascript(js, null) }
        }
        link.onUnpairedByHost = {
            runOnUiThread {
                hideConnectedNotification()
                web.evaluateJavascript("window.onUnlinkedFromPc && window.onUnlinkedFromPc()", null)
            }
        }

        web = WebView(this)
        web.setBackgroundColor(0xFF000000.toInt())
        setContentView(web)

        with(web.settings) {
            javaScriptEnabled = true
            domStorageEnabled = true
            mediaPlaybackRequiresUserGesture = false
            cacheMode = WebSettings.LOAD_DEFAULT
            textZoom = 100
        }
        web.isVerticalScrollBarEnabled = false
        web.isHorizontalScrollBarEnabled = false
        web.webChromeClient = object : WebChromeClient() {
            override fun onPermissionRequest(request: PermissionRequest) {
                val trustedPanel = request.origin.toString() == "https://$ASSET_HOST"
                val asksForCamera = request.resources.toSet() == setOf(PermissionRequest.RESOURCE_VIDEO_CAPTURE)
                runOnUiThread {
                    if (trustedPanel && asksForCamera &&
                        checkSelfPermission(android.Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
                        request.grant(arrayOf(PermissionRequest.RESOURCE_VIDEO_CAPTURE))
                    } else request.deny()
                }
            }

            override fun onConsoleMessage(message: ConsoleMessage): Boolean {
                if (message.messageLevel() == ConsoleMessage.MessageLevel.ERROR)
                    Log.e("HyperDeskWeb", "${message.sourceId()}:${message.lineNumber()} ${message.message()}")
                return true
            }

            override fun onShowFileChooser(
                webView: WebView?,
                filePathCallback: ValueCallback<Array<Uri>>?,
                fileChooserParams: FileChooserParams?
            ): Boolean {
                this@MainActivity.filePathCallback?.onReceiveValue(null)
                this@MainActivity.filePathCallback = filePathCallback

                val intent = fileChooserParams?.createIntent() ?: Intent(Intent.ACTION_GET_CONTENT).apply {
                    type = "*/*"
                    putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
                    addCategory(Intent.CATEGORY_OPENABLE)
                }
                if (fileChooserParams?.mode == FileChooserParams.MODE_OPEN_MULTIPLE) {
                    intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
                }
                try {
                    startActivityForResult(Intent.createChooser(intent, "Select Files to Send to PC"), FILE_CHOOSER_REQUEST)
                } catch (e: Exception) {
                    this@MainActivity.filePathCallback = null
                    return false
                }
                return true
            }
        }
        web.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? {
                val url = request.url
                if (url.host == ASSET_HOST && url.path?.startsWith("/agent/") == true)
                    return if (fromPanel(request)) proxy(request) else FORBIDDEN()
                val r = assetLoader.shouldInterceptRequest(url)
                // the panel is made of ES modules and bundled WOFF2 icon fonts, which need explicit MIME types
                if (r != null) {
                    val p = url.path ?: ""
                    when {
                        p.endsWith(".js") -> r.mimeType = "text/javascript"
                        p.endsWith(".woff2") -> {
                            r.mimeType = "font/woff2"
                            r.responseHeaders = (r.responseHeaders ?: emptyMap()) + mapOf(
                                "Access-Control-Allow-Origin" to "*",
                                "Cache-Control" to "public, max-age=31536000"
                            )
                        }
                    }
                }
                return r
            }

            // Old WebView without document-start scripts: hand the bridge key to the main frame only (evaluateJavascript
            // never runs in iframes), and only when it shows the panel. Bridge calls before it arrives get nothing.
            override fun onPageStarted(view: WebView, url: String?, favicon: android.graphics.Bitmap?) = giveKey(view, url)
            override fun onPageFinished(view: WebView, url: String?) = giveKey(view, url)
        }
        if (documentStartKey)
            WebViewCompat.addDocumentStartJavaScript(web, "window.__phoneboxKey='$bridgeKey';", setOf("https://$ASSET_HOST"))
        web.addJavascriptInterface(Bridge(), "Android")
        // Lets you debug the panel from the computer via chrome://inspect.
        WebView.setWebContentsDebuggingEnabled(BuildConfig.DEBUG)

        web.loadUrl("https://$ASSET_HOST/assets/www/index.html")
        hideSystemUi()
        requestFirstTimePermissions()
    }

    /**
     * Only the panel itself may reach the agent. Every frame of the WebView comes through here, including the sandboxed
     * iframe of a Custom HTML widget, which is meant to talk to the panel through postMessage only. The panel sends
     * X-PhoneBox-Panel on its requests; a sandboxed frame cannot add it without a CORS preflight, which is refused.
     * Images (album art, process icons) cannot carry headers, but they are read-only GETs.
     */
    private fun fromPanel(req: WebResourceRequest): Boolean =
        req.requestHeaders.keys.any { it.equals(PANEL_HEADER, ignoreCase = true) } ||
            (req.method == "GET" && req.url.path in READ_ONLY_IMAGES)

    private fun proxy(req: WebResourceRequest): WebResourceResponse {
        val path = req.url.encodedPath!!.removePrefix("/agent")
        val query = req.url.encodedQuery?.let { "?$it" } ?: ""
        val r = link.request(req.method, path + query)
        val ct = r.contentType ?: "application/octet-stream"
        val mime = ct.substringBefore(';').trim()
        val charset = if (ct.contains("charset=")) ct.substringAfter("charset=").trim() else null
        return WebResourceResponse(mime, charset, r.code, if (r.code < 400) "OK" else "Error", NO_STORE, r.body)
    }
    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) {
            hideSystemUi()
            // Sync any text/image copied in another app right after returning to HyperDesk
            web.postDelayed({ syncPhoneClipboardToPc() }, 180)
        }
    }

    @Suppress("DEPRECATION")
    private fun hideSystemUi() {        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            window.setDecorFitsSystemWindows(false)
            window.insetsController?.let {
                it.hide(WindowInsets.Type.systemBars())
                it.systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            }
        } else {
            window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY or
                View.SYSTEM_UI_FLAG_LAYOUT_STABLE or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION or
                View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or
                View.SYSTEM_UI_FLAG_FULLSCREEN
        }
    }

    /** Volume up / down flip to the previous / next page (unless turned off in the settings). */
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (event.keyCode == KeyEvent.KEYCODE_BACK) {
            if (event.action == KeyEvent.ACTION_UP) {
                web.evaluateJavascript("window.onAndroidBack && window.onAndroidBack()", null)
            }
            return true
        }
        val key = when (event.keyCode) {
            KeyEvent.KEYCODE_VOLUME_UP -> "prev"
            KeyEvent.KEYCODE_VOLUME_DOWN -> "next"
            else -> null
        }
        if (key == null || !volumeKeysFlipPages) return super.dispatchKeyEvent(event)
        if (event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0)
            web.evaluateJavascript("window.onAndroidKey && window.onAndroidKey('$key')", null)
        return true
    }

    @Deprecated("Deprecated in Java")
    override fun onBackPressed() {
        // Kiosk behaviour: Back does not leave the app, it returns to the first page.
        web.evaluateJavascript("window.onAndroidBack && window.onAndroidBack()", null)
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == SCAN_QR_REQUEST) {
            val raw = if (resultCode == RESULT_OK) data?.getStringExtra("SCAN_RESULT") else null
            runOnUiThread {
                if (!raw.isNullOrBlank()) {
                    web.evaluateJavascript("window.onQrScanned && window.onQrScanned(${JSONObject.quote(raw)})", null)
                } else {
                    web.evaluateJavascript("window.onQrScanCancelled && window.onQrScanCancelled()", null)
                }
            }
            return
        }
        if (requestCode == FILE_CHOOSER_REQUEST) {
            if (resultCode == RESULT_OK && data != null) {
                val clipData = data.clipData
                val results = if (clipData != null) {
                    Array(clipData.itemCount) { clipData.getItemAt(it).uri }
                } else {
                    data.data?.let { arrayOf(it) } ?: emptyArray()
                }
                filePathCallback?.onReceiveValue(results)
            } else {
                filePathCallback?.onReceiveValue(null)
            }
            filePathCallback = null
        }
    }

    fun authenticateBiometric() {
        runOnUiThread {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                try {
                    val builder = BiometricPrompt.Builder(this)
                        .setTitle("HyperDesk PC Unlock")
                        .setSubtitle("Confirm fingerprint or screen lock to unlock PC")
                        .setDeviceCredentialAllowed(true)

                    cancelSignal?.cancel()
                    val signal = CancellationSignal()
                    cancelSignal = signal

                    val prompt = builder.build()
                    prompt.authenticate(signal, mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
                        override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult?) {
                            super.onAuthenticationSucceeded(result)
                            web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(true, 'success')", null)
                        }

                        override fun onAuthenticationError(errorCode: Int, errString: CharSequence?) {
                            super.onAuthenticationError(errorCode, errString)
                            val msg = JSONObject.quote(errString?.toString() ?: "error")
                            web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(false, $msg)", null)
                        }

                        override fun onAuthenticationFailed() {
                            super.onAuthenticationFailed()
                        }
                    })
                } catch (e: Exception) {
                    web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(false, ${JSONObject.quote(e.message ?: "error")})", null)
                }
            } else if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
                try {
                    val prompt = BiometricPrompt.Builder(this)
                        .setTitle("HyperDesk PC Unlock")
                        .setSubtitle("Verify fingerprint or PIN to unlock your PC")
                        .setNegativeButton("Cancel", mainExecutor) { _, _ ->
                            web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(false, 'cancelled')", null)
                        }
                        .build()

                    cancelSignal?.cancel()
                    val signal = CancellationSignal()
                    cancelSignal = signal

                    prompt.authenticate(signal, mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
                        override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult?) {
                            super.onAuthenticationSucceeded(result)
                            web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(true, 'success')", null)
                        }

                        override fun onAuthenticationError(errorCode: Int, errString: CharSequence?) {
                            super.onAuthenticationError(errorCode, errString)
                            val msg = JSONObject.quote(errString?.toString() ?: "error")
                            web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(false, $msg)", null)
                        }

                        override fun onAuthenticationFailed() {
                            super.onAuthenticationFailed()
                        }
                    })
                } catch (e: Exception) {
                    web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(false, ${JSONObject.quote(e.message ?: "error")})", null)
                }
            } else {
                web.evaluateJavascript("window.onBiometricAuth && window.onBiometricAuth(true, 'legacy')", null)
            }
        }
    }

    override fun onResume() {
        super.onResume()
        web.onResume()
        stream.start()
        registerWifiMonitor()
        registerClipboardMonitor()
        hideSystemUi()
        sensors?.getDefaultSensor(Sensor.TYPE_LIGHT)?.let { sensors?.registerListener(this, it, SensorManager.SENSOR_DELAY_NORMAL) }
        sensors?.getDefaultSensor(Sensor.TYPE_PROXIMITY)?.let { sensors?.registerListener(this, it, SensorManager.SENSOR_DELAY_NORMAL) }
    }

    override fun onPause() {
        unregisterClipboardMonitor()
        unregisterWifiMonitor()
        sensors?.unregisterListener(this)
        stream.stop()
        web.onPause()
        super.onPause()
    }

    private fun clipHash(kind: String, value: String): String {
        val md = java.security.MessageDigest.getInstance("SHA-256")
        val digest = md.digest("$kind:$value".toByteArray(Charsets.UTF_8))
        return digest.joinToString("") { "%02x".format(it) }
    }

    private fun registerClipboardMonitor() {
        try {
            val cm = getSystemService(android.content.ClipboardManager::class.java) ?: return
            if (clipListener == null) {
                val l = android.content.ClipboardManager.OnPrimaryClipChangedListener {
                    syncPhoneClipboardToPc()
                }
                clipListener = l
                cm.addPrimaryClipChangedListener(l)
            }
        } catch (_: Exception) {}
    }

    private fun unregisterClipboardMonitor() {
        try {
            val cm = getSystemService(android.content.ClipboardManager::class.java) ?: return
            clipListener?.let { cm.removePrimaryClipChangedListener(it) }
            clipListener = null
        } catch (_: Exception) {}
    }

    private fun syncPhoneClipboardToPc() {
        if (!link.isPaired()) return
        if (System.currentTimeMillis() < ignoreNextClipAt) return
        try {
            val cm = getSystemService(android.content.ClipboardManager::class.java) ?: return
            val clip = cm.primaryClip ?: return
            if (clip.itemCount == 0) return
            val item = clip.getItemAt(0)
            val uri = item.uri
            if (uri != null) {
                val mime = contentResolver.getType(uri) ?: ""
                if (mime.startsWith("image/")) {
                    inputExecutor.execute {
                        try {
                            val bytes = contentResolver.openInputStream(uri)?.use { it.readBytes() } ?: return@execute
                            if (bytes.isEmpty() || bytes.size > 2_500_000) return@execute
                            val b64 = "data:$mime;base64," + android.util.Base64.encodeToString(bytes, android.util.Base64.NO_WRAP)
                            val h = clipHash("image", b64)
                            if (h == lastClipHash) return@execute
                            lastClipHash = h
                            val body = JSONObject().put("type", "image").put("content", b64).toString()
                            link.request("POST", "/api/clipboard", body)
                        } catch (_: Exception) {}
                    }
                    return
                }
            }
            val txt = item.coerceToText(this)?.toString() ?: ""
            if (txt.isEmpty()) return
            val h = clipHash("text", txt)
            if (h == lastClipHash) return
            lastClipHash = h
            inputExecutor.execute {
                try {
                    val body = JSONObject().put("type", "text").put("content", txt).toString()
                    link.request("POST", "/api/clipboard", body)
                } catch (_: Exception) {}
            }
        } catch (_: Exception) {}
    }

    private fun registerWifiMonitor() {
        try {
            val cm = getSystemService(android.net.ConnectivityManager::class.java) ?: return
            val req = android.net.NetworkRequest.Builder()
                .addTransportType(android.net.NetworkCapabilities.TRANSPORT_WIFI)
                .build()
            val cb = object : android.net.ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: android.net.Network) {
                    if (link.isPaired()) stream.nudge()
                }
                override fun onLinkPropertiesChanged(network: android.net.Network, linkProperties: android.net.LinkProperties) {
                    if (link.isPaired()) stream.nudge()
                }
            }
            wifiCallback = cb
            cm.registerNetworkCallback(req, cb)
        } catch (_: Exception) {}
    }

    private fun unregisterWifiMonitor() {
        try {
            val cb = wifiCallback ?: return
            wifiCallback = null
            getSystemService(android.net.ConnectivityManager::class.java)?.unregisterNetworkCallback(cb)
        } catch (_: Exception) {}
    }

    /**
     * Room light (lux) and proximity for the panel: brightness that follows the room, the night screen when the room
     * goes dark, and waking the night screen with a wave of the hand. Light is passed on when it changes noticeably.
     */
    override fun onSensorChanged(e: SensorEvent) {
        when (e.sensor.type) {
            Sensor.TYPE_LIGHT -> {
                val lux = e.values[0]
                val now = SystemClock.elapsedRealtime()
                val jump = lastLux < 0 || kotlin.math.abs(lux - lastLux) > maxOf(3f, lastLux * 0.15f)
                if (!jump && now - lastLuxAt < 10_000) return
                if (now - lastLuxAt < 700) return
                lastLux = lux; lastLuxAt = now
                web.evaluateJavascript("window.onAndroidSensor && window.onAndroidSensor('light', $lux)", null)
            }
            Sensor.TYPE_PROXIMITY -> {
                val isNear = e.values[0] < minOf(5f, e.sensor.maximumRange)
                if (isNear == near) return
                near = isNear
                web.evaluateJavascript("window.onAndroidSensor && window.onAndroidSensor('proximity', $isNear)", null)
            }
        }
    }

    override fun onAccuracyChanged(sensor: Sensor, accuracy: Int) {}

    /**
     * Key for the bridge: addJavascriptInterface puts window.Android into EVERY frame of the WebView, including the
     * sandboxed iframe of a Custom HTML widget. Each call therefore carries this key, which only frames of the panel's
     * own origin receive (a document-start script with an origin rule; the sandboxed iframe has an opaque origin).
     * Calls without it do nothing (fail closed). A WebView without document-start scripts gets the key through
     * evaluateJavascript, which only reaches the main frame (see giveKey).
     */
    private val bridgeKey = java.util.UUID.randomUUID().toString()
    private val documentStartKey by lazy { WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT) }

    private fun giveKey(view: WebView, url: String?) {
        if (!documentStartKey && url?.startsWith("https://$ASSET_HOST/") == true)
            view.evaluateJavascript("window.__phoneboxKey='$bridgeKey';", null)
    }

    inner class Bridge {
        private fun ok(key: String) = key == bridgeKey

        @JavascriptInterface
        fun getDeviceId(key: String): String = if (ok(key)) link.deviceId else ""

        @JavascriptInterface
        fun getDeviceModel(key: String): String = if (ok(key)) link.deviceModel else ""

        @JavascriptInterface
        fun getDeviceName(key: String): String {
            if (!ok(key)) return ""
            val globalName = runCatching {
                android.provider.Settings.Global.getString(contentResolver, "device_name")
            }.getOrNull()?.trim()
            if (!globalName.isNullOrEmpty()) return globalName.take(60)
            return "${Build.MANUFACTURER} ${Build.MODEL}".trim().take(60)
        }

        @JavascriptInterface
        fun scanQrCode(key: String) {
            if (!ok(key)) return
            runOnUiThread {
                if (checkSelfPermission(android.Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
                    pendingQrScan = true
                    requestPermissions(arrayOf(android.Manifest.permission.CAMERA), CAMERA_QR_REQUEST)
                    return@runOnUiThread
                }
                launchQrScanner()
            }
        }

        @JavascriptInterface
        fun pairWithQr(key: String, qrData: String): String {
            if (!ok(key)) return """{"ok":false,"error":"unauthorized"}"""
            val friendlyName = getDeviceName(key).ifBlank { link.deviceModel }
            val resultJson = link.pairWithQr(qrData, friendlyName)
            runCatching {
                if (JSONObject(resultJson).optBoolean("ok", false)) {
                    stream.nudge()
                }
            }
            return resultJson
        }

        @JavascriptInterface
        fun pairWithCode(key: String, code: String): String {
            if (!ok(key)) return """{"ok":false,"error":"unauthorized"}"""
            val friendlyName = getDeviceName(key).ifBlank { link.deviceModel }
            val resultJson = link.pairWithCode(code, friendlyName)
            runCatching {
                if (JSONObject(resultJson).optBoolean("ok", false)) {
                    stream.nudge()
                }
            }
            return resultJson
        }

        @JavascriptInterface
        fun setClipboard(key: String, type: String, content: String) {
            if (!ok(key) || content.isEmpty()) return
            val kind = if (type == "image") "image" else "text"
            val h = clipHash(kind, content)
            if (h == lastClipHash) return
            lastClipHash = h
            ignoreNextClipAt = System.currentTimeMillis() + 1800
            runOnUiThread {
                try {
                    val cm = getSystemService(android.content.ClipboardManager::class.java) ?: return@runOnUiThread
                    if (kind == "image") {
                        val b64 = if (content.contains(',')) content.substringAfter(',') else content
                        val bytes = android.util.Base64.decode(b64, android.util.Base64.DEFAULT)
                        val dir = java.io.File(cacheDir, "clipboard").apply { mkdirs() }
                        val file = java.io.File(dir, "pc_clip.png")
                        file.writeBytes(bytes)
                        val uri = androidx.core.content.FileProvider.getUriForFile(
                            this@MainActivity,
                            "$packageName.fileprovider",
                            file
                        )
                        cm.setPrimaryClip(android.content.ClipData.newUri(contentResolver, "HyperDesk Image", uri))
                    } else {
                        cm.setPrimaryClip(android.content.ClipData.newPlainText("HyperDesk", content))
                    }
                } catch (_: Exception) {}
            }
        }

        /** Screen brightness 0..1; a negative value returns control to the system setting. */
        @JavascriptInterface
        fun setBrightness(key: String, value: Float) {
            if (!ok(key)) return
            runOnUiThread {
                val lp = window.attributes
                lp.screenBrightness =
                    if (value < 0f) WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE else value.coerceIn(0.01f, 1f)
                window.attributes = lp
            }
        }

        @JavascriptInterface
        fun haptic(key: String) {
            if (!ok(key)) return
            val v = getSystemService(Vibrator::class.java) ?: return
            if (v.hasVibrator()) v.vibrate(VibrationEffect.createOneShot(14, VibrationEffect.DEFAULT_AMPLITUDE))
        }

        /** Notification vibration; pattern is a "wait,vibrate,wait,vibrate..." list of milliseconds. */
        @JavascriptInterface
        fun buzz(key: String, pattern: String) {
            if (!ok(key)) return
            val v = getSystemService(Vibrator::class.java) ?: return
            val timings = pattern.split(',').mapNotNull { it.trim().toLongOrNull() }.toLongArray()
            if (v.hasVibrator() && timings.isNotEmpty()) v.vibrate(VibrationEffect.createWaveform(timings, -1))
        }

        @JavascriptInterface
        fun battery(key: String): String {
            if (!ok(key)) return "{}"
            val i = registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
            val level = i?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
            val scale = i?.getIntExtra(BatteryManager.EXTRA_SCALE, 100) ?: 100
            val pluggedType = i?.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) ?: 0
            val temp = (i?.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) ?: 0) / 10.0
            val source = when (pluggedType) {
                BatteryManager.BATTERY_PLUGGED_USB -> "usb"
                BatteryManager.BATTERY_PLUGGED_AC -> "ac"
                BatteryManager.BATTERY_PLUGGED_WIRELESS -> "wireless"
                else -> ""
            }
            // The phone's own view of its USB data link (a sticky system broadcast): lets the agent tell a cable that
            // only charges from a host that lost the phone.
            val usb = try {
                registerReceiver(null, IntentFilter("android.hardware.usb.action.USB_STATE"))?.let { u ->
                    JSONObject()
                        .put("connected", u.getBooleanExtra("connected", false))
                        .put("configured", u.getBooleanExtra("configured", false))
                        .put("adb", u.getBooleanExtra("adb", false))
                }
            } catch (_: Exception) { null }
            return JSONObject()
                .put("level", if (level >= 0) level * 100 / scale else -1)
                .put("plugged", pluggedType != 0)
                .put("temp", temp)
                .put("source", source)
                .put("usb", usb ?: JSONObject.NULL)
                .toString()
        }

        /** "usb", "wifi" or "none": how the last agent request was delivered. */
        @JavascriptInterface
        fun transport(key: String): String = if (ok(key)) link.route.name.lowercase() else ""

        /** Whether the volume keys flip pages (true) or change the phone's volume (false). */
        @JavascriptInterface
        fun setVolumeKeys(key: String, enabled: Boolean) { if (ok(key)) volumeKeysFlipPages = enabled }

        /** Whether the phone is set to 24-hour time (Settings › System › Date & time). */
        @JavascriptInterface
        fun is24Hour(key: String): Boolean = if (ok(key)) DateFormat.is24HourFormat(this@MainActivity) else true

        /** Which sensors the phone has: {"light": true, "proximity": true}. */
        @JavascriptInterface
        fun sensors(key: String): String = if (!ok(key)) "{}" else JSONObject()
            .put("light", sensors?.getDefaultSensor(Sensor.TYPE_LIGHT) != null)
            .put("proximity", sensors?.getDefaultSensor(Sensor.TYPE_PROXIMITY) != null)
            .toString()

        /**
         * Screen pinning (lock task without a device owner): Home and Recents stay on the panel until it is unpinned
         * (Back + Overview held together, or turning the setting off). Android asks once to confirm.
         */
        @JavascriptInterface
        fun setPinned(key: String, on: Boolean) {
            if (!ok(key)) return
            runOnUiThread {
                val pinned = getSystemService(ActivityManager::class.java).lockTaskModeState != ActivityManager.LOCK_TASK_MODE_NONE
                try { if (on && !pinned) startLockTask() else if (!on && pinned) stopLockTask() } catch (_: Exception) {}
            }
        }

        /** The computers this phone is paired with (for switching over Wi-Fi). */
        @JavascriptInterface
        fun pcs(key: String): String = if (ok(key)) link.pcsJson() else "[]"

        /** Switches to another paired computer and reloads the panel from it. */
        @JavascriptInterface
        fun selectPc(key: String, id: String) {
            if (!ok(key) || !link.select(id)) return
            runOnUiThread { stream.stop(); stream.start(); web.reload() }
        }

        @JavascriptInterface
        fun forgetPc(key: String, id: String) { if (ok(key)) link.forget(id) }

        @JavascriptInterface
        fun forgetAllPcs(key: String) { if (ok(key)) link.forgetAll() }

        /** "landscape" (default), "portrait" or "auto" (follow the phone). */
        @JavascriptInterface
        fun setOrientation(key: String, mode: String) {
            if (!ok(key)) return
            runOnUiThread {
                val want = when (mode) {
                    "portrait" -> ActivityInfo.SCREEN_ORIENTATION_SENSOR_PORTRAIT
                    "auto" -> ActivityInfo.SCREEN_ORIENTATION_FULL_SENSOR
                    else -> ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
                }
                if (requestedOrientation != want) requestedOrientation = want
            }
        }

        /** Offers the panel as a home app (see HomeAlias in the manifest); the agent can then make it the default. */
        @JavascriptInterface
        fun setHomeScreen(key: String, on: Boolean) {
            if (!ok(key)) return
            val alias = ComponentName(this@MainActivity, "$packageName.HomeAlias")
            val want = if (on) PackageManager.COMPONENT_ENABLED_STATE_ENABLED else PackageManager.COMPONENT_ENABLED_STATE_DISABLED
            if (packageManager.getComponentEnabledSetting(alias) != want)
                packageManager.setComponentEnabledSetting(alias, want, PackageManager.DONT_KILL_APP)
        }

        @JavascriptInterface
        fun version(key: String): String = if (ok(key)) packageManager.getPackageInfo(packageName, 0).versionName ?: "" else ""

        @JavascriptInterface
        fun biometricAuth(key: String) {
            if (!ok(key)) return
            this@MainActivity.authenticateBiometric()
        }

        @JavascriptInterface
        fun biometricAuth() {
            this@MainActivity.authenticateBiometric()
        }

        @JavascriptInterface
        fun setConnectionStatus(key: String, connected: Boolean, pcName: String) {
            if (!ok(key)) return
            runOnUiThread {
                if (connected) this@MainActivity.showConnectedNotification(pcName)
                else this@MainActivity.hideConnectedNotification()
            }
        }

        @JavascriptInterface
        fun showFileSentNotification(key: String, fileNames: String, pcName: String) {
            if (!ok(key)) return
            runOnUiThread {
                this@MainActivity.showFileSentNotification(fileNames, pcName)
            }
        }

        @JavascriptInterface
        fun showSoftKeyboard(key: String) {
            if (!ok(key)) return
            runOnUiThread {
                try {
                    web.requestFocus()
                    val imm = getSystemService(android.view.inputmethod.InputMethodManager::class.java)
                    imm?.showSoftInput(web, android.view.inputmethod.InputMethodManager.SHOW_IMPLICIT)
                } catch (_: Exception) {}
            }
        }

        @JavascriptInterface
        fun sendMouseMove(key: String, dx: Float, dy: Float, speed: Float) {
            if (!ok(key)) return
            synchronized(pendingMoveLock) {
                pendingDx += dx
                pendingDy += dy
                pendingMoveSpeed = speed
                if (moveScheduled) return
                moveScheduled = true
            }
            inputExecutor.execute {
                while (true) {
                    var sendDx: Float
                    var sendDy: Float
                    var sendSpeed: Float
                    synchronized(pendingMoveLock) {
                        sendDx = pendingDx
                        sendDy = pendingDy
                        sendSpeed = pendingMoveSpeed
                        if (kotlin.math.abs(sendDx) < 0.25f && kotlin.math.abs(sendDy) < 0.25f) {
                            moveScheduled = false
                            return@execute
                        }
                        pendingDx = 0f
                        pendingDy = 0f
                    }
                    val body = "{\"action\":\"move\",\"dx\":$sendDx,\"dy\":$sendDy,\"speed\":$sendSpeed}"
                    try { link.fastRequest("POST", "/input/mouse", body) } catch (_: Exception) {}
                }
            }
        }

        @JavascriptInterface
        fun sendInputAsync(key: String, path: String, body: String?) {
            if (!ok(key)) return
            inputExecutor.execute {
                try { link.fastRequest("POST", path, body) } catch (_: Exception) {}
            }
        }

        @JavascriptInterface
        fun apiCall(key: String, method: String, path: String, body: String?): String {
            if (!ok(key)) return """{"error":"unauthorized"}"""
            return try {
                val r = link.request(method, path, body)
                r.body.bufferedReader(Charsets.UTF_8).use { it.readText() }
            } catch (e: Exception) {
                """{"error":"${e.message}"}"""
            }
        }
    }

    private val PERM_REQUEST_CODE = 2001
    private val CAMERA_QR_REQUEST = 2002
    private var pendingQrScan = false

    private fun launchQrScanner() {
        try {
            val intent = Intent(this@MainActivity, com.journeyapps.barcodescanner.CaptureActivity::class.java).apply {
                action = "com.google.zxing.client.android.SCAN"
                putExtra("SCAN_MODE", "QR_CODE_MODE")
                putExtra("PROMPT_MESSAGE", "Scan the HyperDesk QR code on your laptop")
                putExtra("BEEP_ENABLED", false)
            }
            startActivityForResult(intent, SCAN_QR_REQUEST)
        } catch (e: Exception) {
            web.evaluateJavascript("window.onQrScanCancelled && window.onQrScanCancelled(${JSONObject.quote(e.message ?: "Scanner unavailable")})", null)
        }
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == CAMERA_QR_REQUEST) {
            val granted = grantResults.isNotEmpty() && grantResults[0] == PackageManager.PERMISSION_GRANTED
            if (granted && pendingQrScan) {
                pendingQrScan = false
                launchQrScanner()
            } else {
                pendingQrScan = false
                web.evaluateJavascript("window.onQrScanCancelled && window.onQrScanCancelled('Camera permission is required to scan QR code')", null)
            }
        }
    }
    private fun requestFirstTimePermissions() {
        val prefs = getSharedPreferences("hyperdesk_prefs", MODE_PRIVATE)
        if (prefs.getBoolean("perms_requested", false)) return
        prefs.edit().putBoolean("perms_requested", true).apply()
        val needed = mutableListOf<String>()
        if (checkSelfPermission(android.Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED)
            needed.add(android.Manifest.permission.CAMERA)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            needed.add(android.Manifest.permission.POST_NOTIFICATIONS)
        if (needed.isNotEmpty())
            requestPermissions(needed.toTypedArray(), PERM_REQUEST_CODE)
    }

    companion object {
        private const val ASSET_HOST = "appassets.androidplatform.net"
        private val NO_STORE = mapOf("Cache-Control" to "no-store")
        private const val PANEL_HEADER = "X-PhoneBox-Panel"
        private val READ_ONLY_IMAGES = setOf("/agent/api/art", "/agent/api/procs/icon", "/agent/api/controls/radio-logo", "/agent/api/mirror/screen", "/agent/api/mirror/camera")
        private fun FORBIDDEN() = WebResourceResponse("text/plain", "utf-8", 403, "Forbidden", NO_STORE, java.io.ByteArrayInputStream(ByteArray(0)))
    }
}
