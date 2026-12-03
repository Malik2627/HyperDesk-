package com.phynex.hyperdesk

import android.content.Context
import android.os.Build
import android.provider.Settings
import androidx.webkit.WebViewCompat
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.net.URL
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.ExecutorCompletionService
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicReference
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocketFactory
import javax.net.ssl.X509TrustManager

/**
 * Connection to the HyperDesk agent on the PC.
 *
 * 1. Wi-Fi / Tailscale: https://<pc-address>:<port>. The address list, a token and the SHA-256 fingerprint of the
 *    agent's self-signed certificate are received via QR pairing and stored. Only that exact certificate is
 *    trusted (pinning), and every request carries the token + device id.
 * 2. USB: http://127.0.0.1:8765, tunnelled by "adb reverse" while the cable is plugged in (only for an already-paired PC).
 *
 * When unpaired, the phone will not connect over USB or Wi-Fi until paired via QR code.
 */
class AgentLink(context: Context) {

    class Reply(val code: Int, val contentType: String?, val body: InputStream)

    enum class Route { USB, WIFI, NONE }

    @Volatile var route: Route = Route.NONE
        private set

    @Volatile var onUnpairedByHost: (() -> Unit)? = null

    private val prefs = context.getSharedPreferences("pairing", Context.MODE_PRIVATE)

    /** A computer this phone is paired with; the certificate fingerprint is its id. */
    private class Pc(val id: String, val name: String, val hosts: List<String>, val port: Int, val token: String) {
        fun json(): JSONObject = JSONObject().put("id", id).put("name", name).put("hosts", JSONArray(hosts)).put("port", port).put("token", token)
        companion object {
            fun from(j: JSONObject) = Pc(j.getString("id"), j.optString("name"),
                j.getJSONArray("hosts").let { a -> (0 until a.length()).map { a.getString(it) } }, j.getInt("port"), j.getString("token"))
        }
    }

    @Volatile private var pcs: List<Pc> = loadPcs()
    @Volatile private var activeId: String? = prefs.getString("active", null)

    private fun loadPcs(): List<Pc> {
        // 0.6.x stored a single pairing in plain keys; move it into the list
        if (!prefs.contains("pcs") && prefs.getBoolean("enabled", false)) {
            val fp = prefs.getString("fingerprint", null)
            val token = prefs.getString("token", null)
            if (fp != null && token != null) {
                val pc = Pc(fp, prefs.getString("pc", "") ?: "", prefs.getString("hosts", "")!!.split(',').filter { it.isNotBlank() }, prefs.getInt("port", 8766), token)
                prefs.edit().clear().putString("pcs", JSONArray().put(pc.json()).toString()).putString("active", fp).apply()
            }
        }
        return try {
            val a = JSONArray(prefs.getString("pcs", "[]"))
            (0 until a.length()).mapNotNull { runCatching { Pc.from(a.getJSONObject(it)) }.getOrNull() }
        } catch (_: Exception) { emptyList() }
    }

    private fun savePcs(list: List<Pc>, active: String?) {
        pcs = list
        activeId = active
        prefs.edit().putString("pcs", JSONArray().apply { list.forEach { put(it.json()) } }.toString()).putString("active", active).apply()
    }

    private fun activePc(): Pc? = pcs.firstOrNull { it.id == activeId } ?: pcs.firstOrNull()

    /** The paired computers for the panel: [{"id", "name", "active"}]. */
    fun pcsJson(): String {
        val active = activePc()?.id
        return JSONArray().apply { pcs.forEach { put(JSONObject().put("id", it.id).put("name", it.name).put("active", it.id == active)) } }.toString()
    }

    /** Makes another paired computer the one used over Wi-Fi. */
    fun select(id: String): Boolean {
        if (pcs.none { it.id == id }) return false
        savePcs(pcs, id)
        factory = null
        preferredHost = 0
        return true
    }

    fun isPaired(): Boolean = pcs.isNotEmpty()

    fun forget(id: String) {
        val rest = pcs.filter { it.id != id }
        savePcs(rest, if (activeId == id) rest.firstOrNull()?.id else activeId)
    }

    fun forgetAll() {
        savePcs(emptyList(), null)
        factory = null
        preferredHost = 0
        route = Route.NONE
    }
    private val appVersion = context.packageManager.getPackageInfo(context.packageName, 0).versionName ?: ""
    // Identifies this phone to the agent (several phones can show different pages): a short hash of the app-scoped
    // Android id, and the model name.
    val deviceId = MessageDigest.getInstance("SHA-256")
        .digest((Settings.Secure.getString(context.contentResolver, Settings.Secure.ANDROID_ID) ?: "unknown").toByteArray())
        .take(6).joinToString("") { "%02x".format(it) }
    val deviceModel = "${Build.MANUFACTURER} ${Build.MODEL}".filter { it in ' '..'~' }.trim().take(40)
    private val webViewInfo = runCatching {
        WebViewCompat.getCurrentWebViewPackage(context)?.let { p ->
            "${p.packageName}/${p.versionName ?: ""}".filter { it in ' '..'~' }.trim().take(80)
        } ?: ""
    }.getOrDefault("")
    private val background = Executors.newSingleThreadExecutor()
    @Volatile private var lastPair = 0L
    @Volatile private var preferredHost = 0
    @Volatile private var factory: Pair<String, SSLSocketFactory>? = null
    @Volatile private var lastUsbFailAt = 0L

    /** Pairs with a laptop over Wi-Fi using the scanned QR JSON payload (or host:port|token|name|pin). */
    fun pairWithQr(qrRaw: String, friendlyDeviceName: String): String {
        return try {
            val trimmed = qrRaw.trim()
            val hosts = mutableListOf<String>()
            var port = 8766
            var token = ""
            var pin = ""
            var pcName = "HyperDesk PC"

            if (trimmed.startsWith("{")) {
                val j = JSONObject(trimmed)
                pcName = j.optString("name", pcName).ifBlank { pcName }
                port = j.optInt("port", 8766)
                token = j.optString("token", "").ifBlank { j.optString("code", "") }
                pin = j.optString("pin", "")
                val hArr = j.optJSONArray("hosts")
                if (hArr != null) {
                    for (i in 0 until hArr.length()) {
                        val h = hArr.optString(i).trim()
                        if (h.isNotEmpty() && !hosts.contains(h)) hosts.add(h)
                    }
                }
                val singleHost = j.optString("host", "").trim()
                if (singleHost.isNotEmpty() && !hosts.contains(singleHost)) hosts.add(singleHost)
            } else if (trimmed.contains("|")) {
                val parts = trimmed.split("|")
                val hp = parts[0].trim()
                if (hp.contains(":")) {
                    hosts.add(hp.substringBefore(":"))
                    port = hp.substringAfter(":").toIntOrNull() ?: 8766
                } else if (hp.isNotEmpty()) {
                    hosts.add(hp)
                }
                token = parts.getOrNull(1)?.trim() ?: ""
                pcName = parts.getOrNull(2)?.trim()?.ifBlank { pcName } ?: pcName
                pin = parts.getOrNull(3)?.trim() ?: ""
            } else {
                return JSONObject().put("ok", false).put("error", "Invalid QR code format. Please scan the QR code on your laptop.").toString()
            }

            if (hosts.isEmpty() || token.isBlank() || pin.isBlank()) {
                return JSONObject().put("ok", false).put("error", "QR code is missing laptop connection details. Click Regenerate QR on laptop and scan again.").toString()
            }

            val f = pinnedFactory(pin)
            val payload = JSONObject()
                .put("token", token)
                .put("deviceId", deviceId)
                .put("deviceName", friendlyDeviceName.ifBlank { deviceModel }.ifBlank { "Android phone" })
                .put("model", deviceModel)
                .toString()

            var lastErr = "Could not reach laptop on Wi-Fi (${hosts.joinToString()}). Make sure both devices are on the same Wi-Fi network."
            for (host in hosts) {
                try {
                    val c = URL("https://$host:$port/api/devices/pair").openConnection() as HttpsURLConnection
                    c.sslSocketFactory = f
                    c.hostnameVerifier = javax.net.ssl.HostnameVerifier { _, _ -> true }
                    c.connectTimeout = 2500
                    c.readTimeout = 5000
                    c.requestMethod = "POST"
                    c.setRequestProperty("X-PhoneBox-App", appVersion)
                    c.setRequestProperty("X-PhoneBox-Device", deviceId)
                    c.setRequestProperty("X-PhoneBox-Model", deviceModel)
                    if (webViewInfo.isNotEmpty()) c.setRequestProperty("X-PhoneBox-WebView", webViewInfo)
                    c.setRequestProperty("Content-Type", "application/json; charset=utf-8")
                    c.doOutput = true
                    val bytes = payload.toByteArray(Charsets.UTF_8)
                    c.setFixedLengthStreamingMode(bytes.size)
                    c.outputStream.use { it.write(bytes) }

                    val code = c.responseCode
                    val bodyStr = ((if (code >= 400) c.errorStream else c.inputStream) ?: ByteArrayInputStream(ByteArray(0)))
                        .bufferedReader(Charsets.UTF_8).use { it.readText() }

                    if (code in 200..299) {
                        val resp = JSONObject(bodyStr)
                        val finalPin = resp.optString("pin", pin).ifBlank { pin }
                        val finalPcName = resp.optString("pcName", pcName).ifBlank { pcName }
                        val finalPort = resp.optInt("port", port)
                        val lanToken = resp.optString("lanToken", "")
                        if (lanToken.isBlank()) {
                            return JSONObject().put("ok", false).put("error", "Laptop did not issue a Wi-Fi token.").toString()
                        }
                        val mergedHosts = mutableListOf(host)
                        val rHosts = resp.optJSONArray("hosts")
                        if (rHosts != null) {
                            for (i in 0 until rHosts.length()) {
                                val h = rHosts.optString(i).trim()
                                if (h.isNotEmpty() && !mergedHosts.contains(h)) mergedHosts.add(h)
                            }
                        }
                        hosts.forEach { if (!mergedHosts.contains(it)) mergedHosts.add(it) }

                        val pc = Pc(finalPin, finalPcName, mergedHosts, finalPort, lanToken)
                        savePcs(pcs.filter { it.id != pc.id } + pc, pc.id)
                        factory = finalPin to pinnedFactory(finalPin)
                        preferredHost = 0
                        route = Route.WIFI
                        return JSONObject()
                            .put("ok", true)
                            .put("pcName", finalPcName)
                            .put("hosts", JSONArray(mergedHosts))
                            .put("port", finalPort)
                            .toString()
                    } else {
                        val errMsg = runCatching { JSONObject(bodyStr).optString("error") }.getOrNull()?.ifBlank { null }
                            ?: "Pairing rejected (HTTP $code)"
                        return JSONObject().put("ok", false).put("error", errMsg).toString()
                    }
                } catch (e: Exception) {
                    lastErr = "Cannot connect to $host:$port (${e.message ?: "network error"}). Ensure phone & laptop are on the same Wi-Fi."
                }
            }
            JSONObject().put("ok", false).put("error", lastErr).toString()
        } catch (e: Exception) {
            JSONObject().put("ok", false).put("error", e.message ?: "Pairing error").toString()
        }
    }

    /**
     * Pairs using ONLY the short 6-char manual code shown on the laptop screen (discovering laptops on the local Wi-Fi subnet).
     * Verifies the server certificate fingerprint returned in the authenticated pair response against the live TLS session.
     */
    fun pairWithCode(rawCode: String, friendlyDeviceName: String = ""): String {
        val code = rawCode.trim().replace(" ", "").replace("-", "").uppercase()
        if (code.length < 4) {
            return JSONObject().put("ok", false).put("error", "Enter the pairing code displayed on your laptop.").toString()
        }
        val defaultPort = 8766
        val candidateTargets = linkedSetOf<Pair<String, Int>>()
        pcs.forEach { pc ->
            pc.hosts.forEach { h ->
                candidateTargets.add(h to pc.port)
                if (pc.port != defaultPort) candidateTargets.add(h to defaultPort)
            }
        }
        val prefixes = localWifiSubnets()
        for (prefix in prefixes) {
            for (i in 1..254) {
                candidateTargets.add("$prefix$i" to defaultPort)
            }
        }
        if (candidateTargets.isEmpty()) {
            return JSONObject().put("ok", false).put("error", "Connect your phone to the same Wi-Fi network as your laptop first.").toString()
        }

        val payload = JSONObject()
            .put("token", code)
            .put("deviceId", deviceId)
            .put("deviceName", friendlyDeviceName.ifBlank { deviceModel }.ifBlank { "Android phone" })
            .put("model", deviceModel)
            .toString()

        val executor = Executors.newFixedThreadPool(64)
        val completion = ExecutorCompletionService<Unit>(executor)
        val matched = AtomicReference<String?>(null)
        val rejectedErr = AtomicReference<String?>(null)
        try {
            val tasks = candidateTargets.map { (targetIp, targetPort) ->
                Runnable {
                    if (matched.get() != null) return@Runnable
                    try {
                        val socket = Socket()
                        socket.connect(InetSocketAddress(targetIp, targetPort), 550)
                        socket.close()

                        val seenPin = AtomicReference("")
                        val captureTm = object : X509TrustManager {
                            override fun checkClientTrusted(c: Array<X509Certificate>, a: String) {}
                            override fun checkServerTrusted(c: Array<X509Certificate>, a: String) {
                                if (c.isEmpty()) throw CertificateException("No cert")
                                val fp = MessageDigest.getInstance("SHA-256").digest(c[0].encoded).joinToString("") { "%02x".format(it) }
                                seenPin.set(fp)
                            }
                            override fun getAcceptedIssuers(): Array<X509Certificate> = arrayOf()
                        }
                        val sslCtx = SSLContext.getInstance("TLS")
                        sslCtx.init(null, arrayOf(captureTm), SecureRandom())

                        val c = URL("https://$targetIp:$targetPort/api/devices/pair").openConnection() as HttpsURLConnection
                        c.sslSocketFactory = sslCtx.socketFactory
                        c.hostnameVerifier = javax.net.ssl.HostnameVerifier { _, _ -> true }
                        c.connectTimeout = 1500
                        c.readTimeout = 2500
                        c.requestMethod = "POST"
                        c.setRequestProperty("X-PhoneBox-App", appVersion)
                        c.setRequestProperty("X-PhoneBox-Device", deviceId)
                        c.setRequestProperty("X-PhoneBox-Model", deviceModel)
                        if (webViewInfo.isNotEmpty()) c.setRequestProperty("X-PhoneBox-WebView", webViewInfo)
                        c.setRequestProperty("Content-Type", "application/json; charset=utf-8")
                        c.doOutput = true
                        val bytes = payload.toByteArray(Charsets.UTF_8)
                        c.setFixedLengthStreamingMode(bytes.size)
                        c.outputStream.use { it.write(bytes) }

                        val respCode = c.responseCode
                        val bodyStr = ((if (respCode >= 400) c.errorStream else c.inputStream) ?: ByteArrayInputStream(ByteArray(0)))
                            .bufferedReader(Charsets.UTF_8).use { it.readText() }
                        if (respCode in 200..299) {
                            val resp = JSONObject(bodyStr)
                            val finalPin = resp.optString("pin", seenPin.get()).ifBlank { seenPin.get() }
                            val lanToken = resp.optString("lanToken", "")
                            if (lanToken.isNotBlank() && finalPin.equals(seenPin.get(), ignoreCase = true)) {
                                val finalPcName = resp.optString("pcName", "HyperDesk PC").ifBlank { "HyperDesk PC" }
                                val finalPort = resp.optInt("port", targetPort)
                                val mergedHosts = mutableListOf(targetIp)
                                val rHosts = resp.optJSONArray("hosts")
                                if (rHosts != null) {
                                    for (idx in 0 until rHosts.length()) {
                                        val h = rHosts.optString(idx).trim()
                                        if (h.isNotEmpty() && !mergedHosts.contains(h)) mergedHosts.add(h)
                                    }
                                }
                                synchronized(this) {
                                    if (matched.get() == null) {
                                        val pc = Pc(finalPin, finalPcName, mergedHosts, finalPort, lanToken)
                                        savePcs(pcs.filter { it.id != pc.id } + pc, pc.id)
                                        factory = finalPin to pinnedFactory(finalPin)
                                        preferredHost = 0
                                        route = Route.WIFI
                                        matched.set(
                                            JSONObject()
                                                .put("ok", true)
                                                .put("pcName", finalPcName)
                                                .put("hosts", JSONArray(mergedHosts))
                                                .put("port", finalPort)
                                                .toString()
                                        )
                                    }
                                }
                            }
                        } else if (respCode in listOf(400, 401, 403, 409) && seenPin.get().isNotEmpty()) {
                            val errMsg = runCatching { JSONObject(bodyStr).optString("error") }.getOrNull()?.ifBlank { null }
                            if (errMsg != null) rejectedErr.compareAndSet(null, errMsg)
                        }
                    } catch (_: Exception) {}
                }
            }
            tasks.forEach { completion.submit(it, Unit) }
            val deadline = System.currentTimeMillis() + 6000L
            for (ignored in tasks.indices) {
                if (matched.get() != null) break
                val remaining = deadline - System.currentTimeMillis()
                if (remaining <= 0) break
                val done = completion.poll(remaining, TimeUnit.MILLISECONDS) ?: break
                runCatching { done.get() }
            }
        } finally {
            executor.shutdownNow()
        }

        return matched.get() ?: JSONObject()
            .put("ok", false)
            .put("error", rejectedErr.get() ?: "No laptop accepted code $code on Wi-Fi. Check the code on your laptop, ensure Wi-Fi is enabled in HyperDesk, and allow HyperDesk / port $defaultPort through Windows Firewall.")
            .toString()
    }

    /** Opens a long-lived GET (the live stream) over the best route; null when unpaired or unreachable. */
    fun stream(path: String): Pair<Route, Reply>? {
        if (!isPaired()) {
            route = Route.NONE
            return null
        }
        usb("GET", path, STREAM_READ_TIMEOUT)?.let { route = Route.USB; return Route.USB to it }
        wifi("GET", path, STREAM_READ_TIMEOUT)?.let { route = Route.WIFI; return Route.WIFI to it }
        return null
    }

    /** Forwards a request (method + path with query) to the agent over the best available route. */
    fun request(method: String, pathAndQuery: String, body: String? = null): Reply {
        if (!isPaired()) {
            route = Route.NONE
            return Reply(503, "application/json", ByteArrayInputStream("""{"error":"not paired"}""".toByteArray()))
        }
        val normalized = if (pathAndQuery.startsWith("/api/")) pathAndQuery else if (pathAndQuery.startsWith("/")) "/api$pathAndQuery" else "/api/$pathAndQuery"
        usb(method, normalized, 20000, body)?.let {
            route = Route.USB
            maybePair()
            return it
        }
        wifi(method, normalized, 20000, body)?.let {
            route = Route.WIFI
            return it
        }
        route = Route.NONE
        return Reply(503, "application/json", ByteArrayInputStream("""{"error":"offline"}""".toByteArray()))
    }

    /** Low-latency fire-and-drain request for touchpad/keyboard events: reuses Keep-Alive sockets and avoids subnet scans. */
    fun fastRequest(method: String, pathAndQuery: String, body: String? = null): Boolean {
        if (!isPaired()) return false
        val normalized = if (pathAndQuery.startsWith("/api/")) pathAndQuery else if (pathAndQuery.startsWith("/")) "/api$pathAndQuery" else "/api/$pathAndQuery"
        val now = System.currentTimeMillis()
        val skipUsb = route == Route.WIFI && (now - lastUsbFailAt) < 5000L
        val reply = if (!skipUsb) {
            usb(method, normalized, 2000, body, connectTimeoutMs = 400)?.also { route = Route.USB }
                ?: wifi(method, normalized, 2000, body, allowSubnetScan = false, connectTimeoutMs = 900)?.also { route = Route.WIFI }
        } else {
            wifi(method, normalized, 2000, body, allowSubnetScan = false, connectTimeoutMs = 900)?.also { route = Route.WIFI }
                ?: usb(method, normalized, 2000, body, connectTimeoutMs = 400)?.also { route = Route.USB }
        }
        if (reply == null) return false
        runCatching {
            reply.body.use { stream ->
                val buf = ByteArray(256)
                while (stream.read(buf) != -1) { /* drain so HttpURLConnection can reuse the Keep-Alive socket */ }
            }
        }
        return reply.code in 200..299
    }

    private fun usb(method: String, pathAndQuery: String, readTimeout: Int = 20000, body: String? = null, connectTimeoutMs: Int = 800): Reply? = try {
        val c = URL("$USB_BASE$pathAndQuery").openConnection() as HttpURLConnection
        c.connectTimeout = connectTimeoutMs // refused quickly when no adb reverse tunnel exists
        val r = send(c, method, readTimeout, body)
        // Reject if USB points to an unauthorized / different laptop
        if (r.code == 401) {
            r.body.close()
            lastUsbFailAt = System.currentTimeMillis()
            null
        } else r
    } catch (e: Exception) {
        lastUsbFailAt = System.currentTimeMillis()
        null
    }

    @Volatile private var lastSubnetScan = 0L

    private fun localWifiSubnets(): List<String> {
        val wlan = mutableListOf<String>()
        val otherLan = mutableListOf<String>()
        runCatching {
            for (ni in NetworkInterface.getNetworkInterfaces().toList()) {
                if (!ni.isUp || ni.isLoopback) continue
                val n = ni.name.lowercase()
                if (n.contains("rmnet") || n.contains("ccmni") || n.contains("tun") || n.contains("ppp") || n.contains("dummy")) continue
                for (addr in ni.inetAddresses.toList()) {
                    if (addr is Inet4Address && !addr.isLoopbackAddress && !addr.isLinkLocalAddress) {
                        val b = addr.address.map { it.toInt() and 0xFF }
                        val isPrivate = b[0] == 10 || (b[0] == 172 && b[1] in 16..31) || (b[0] == 192 && b[1] == 168)
                        if (!isPrivate) continue
                        val prefix = addr.hostAddress?.substringBeforeLast('.')?.plus(".") ?: continue
                        if (n.startsWith("wlan")) wlan.add(prefix) else otherLan.add(prefix)
                    }
                }
            }
        }
        return (wlan + otherLan).distinct()
    }

    private fun findNewHostOnSubnet(pc: Pc, pin: String, port: Int, token: String, f: SSLSocketFactory): String? {
        val now = System.currentTimeMillis()
        if (now - lastSubnetScan < 10_000) return null
        lastSubnetScan = now

        val prefixes = localWifiSubnets()
        if (prefixes.isEmpty()) return null
        val executor = Executors.newFixedThreadPool(32)
        val found = AtomicReference<String?>(null)
        val unauthorizedFound = AtomicReference<Boolean>(false)

        try {
            val tasks = prefixes.flatMap { prefix ->
                (1..254).map { i ->
                    val targetIp = "$prefix$i"
                    Runnable {
                        if (found.get() != null || unauthorizedFound.get()) return@Runnable
                        try {
                            val socket = Socket()
                            socket.connect(InetSocketAddress(targetIp, port), 350)
                            socket.close()
                            val c = URL("https://$targetIp:$port/api/state").openConnection() as HttpsURLConnection
                            c.sslSocketFactory = f
                            c.hostnameVerifier = javax.net.ssl.HostnameVerifier { _, _ -> true }
                            c.connectTimeout = 1500
                            c.readTimeout = 1500
                            c.setRequestProperty("Authorization", "Bearer $token")
                            c.setRequestProperty("X-PhoneBox-App", appVersion)
                            c.setRequestProperty("X-PhoneBox-Device", deviceId)
                            c.setRequestProperty("X-PhoneBox-Model", deviceModel)
                            val code = c.responseCode
                            if (code in 200..399) {
                                found.compareAndSet(null, targetIp)
                            } else if (code == 401) {
                                // Exact pinned TLS cert matched our paired PC, and it says we were unlinked
                                unauthorizedFound.set(true)
                            }
                        } catch (_: Exception) {}
                    }
                }
            }
            val futures = tasks.map { executor.submit(it) }
            for (future in futures) {
                try { future.get(2, TimeUnit.SECONDS) } catch (_: Exception) {}
                if (found.get() != null || unauthorizedFound.get()) break
            }
        } finally {
            executor.shutdownNow()
        }

        if (unauthorizedFound.get()) {
            forget(pc.id)
            onUnpairedByHost?.invoke()
            return null
        }

        val newIp = found.get()
        if (newIp != null && !pc.hosts.contains(newIp)) {
            val updated = Pc(pc.id, pc.name, (listOf(newIp) + pc.hosts).distinct(), pc.port, pc.token)
            savePcs(pcs.filter { it.id != pc.id } + updated, pc.id)
        }
        return newIp
    }

    private fun wifi(
        method: String,
        pathAndQuery: String,
        readTimeout: Int = 20000,
        body: String? = null,
        allowSubnetScan: Boolean = true,
        connectTimeoutMs: Int = 4500
    ): Reply? {
        val pc = activePc() ?: return null
        val hosts = pc.hosts
        val token = pc.token
        val pin = pc.id
        val port = pc.port
        if (hosts.isEmpty()) return null
        // Reuse one socket factory per pinned certificate so HTTPS connections are kept alive between requests.
        val f = factory?.takeIf { it.first == pin }?.second ?: pinnedFactory(pin).also { factory = pin to it }
        // Start with the address that worked last time.
        val order = hosts.indices.sortedBy { if (it == preferredHost) -1 else it }
        for (i in order) {
            try {
                val c = URL("https://${hosts[i]}:$port$pathAndQuery").openConnection() as HttpsURLConnection
                c.sslSocketFactory = f
                c.hostnameVerifier = javax.net.ssl.HostnameVerifier { _, _ -> true } // identity is the pinned certificate
                c.connectTimeout = connectTimeoutMs
                c.setRequestProperty("Authorization", "Bearer $token")
                val r = send(c, method, readTimeout, body)
                if (r.code == 401) {
                    r.body.close()
                    forget(pc.id)
                    onUnpairedByHost?.invoke()
                    return null
                }
                preferredHost = i
                return r
            } catch (e: Exception) {
                // try the next address
            }
        }
        if (!allowSubnetScan) return null
        // If all saved addresses failed (e.g. laptop got a new IP address after restart), scan local Wi-Fi subnet
        findNewHostOnSubnet(pc, pin, port, token, f)?.let { newHost ->
            try {
                val c = URL("https://$newHost:$port$pathAndQuery").openConnection() as HttpsURLConnection
                c.sslSocketFactory = f
                c.hostnameVerifier = javax.net.ssl.HostnameVerifier { _, _ -> true }
                c.connectTimeout = 2000
                c.setRequestProperty("Authorization", "Bearer $token")
                val r = send(c, method, readTimeout, body)
                if (r.code == 401) {
                    r.body.close()
                    forget(pc.id)
                    onUnpairedByHost?.invoke()
                    return null
                }
                preferredHost = 0
                return r
            } catch (_: Exception) {}
        }
        return null
    }

    private fun send(c: HttpURLConnection, method: String, readTimeout: Int = 20000, body: String? = null): Reply {
        val isWrite = method == "POST" || method == "PUT" || method == "DELETE"
        c.requestMethod = method
        c.setRequestProperty("X-PhoneBox-App", appVersion) // lets the agent offer updates
        c.setRequestProperty("X-PhoneBox-Device", deviceId)
        c.setRequestProperty("X-PhoneBox-Model", deviceModel)
        if (webViewInfo.isNotEmpty()) c.setRequestProperty("X-PhoneBox-WebView", webViewInfo)
        // A workflow or service restart can take longer than a state poll.
        c.readTimeout = if (isWrite) 30000 else readTimeout
        c.useCaches = false
        if (body != null) {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json; charset=utf-8")
            val bytes = body.toByteArray(Charsets.UTF_8)
            c.setFixedLengthStreamingMode(bytes.size)
            c.outputStream.use { it.write(bytes) }
        } else if (isWrite) {
            c.doOutput = true
            c.setFixedLengthStreamingMode(0)
            c.outputStream.close()
        }
        val code = try { c.responseCode } catch (e: java.io.IOException) {
            if (!isWrite) throw e
            // The command body was already submitted. Trying the Wi-Fi route now could run a macro or toggle twice.
            c.disconnect()
            return Reply(504, "application/json", ByteArrayInputStream("""{"ok":false,"error":"The command result is unknown; check the computer before retrying"}""".toByteArray()))
        }
        val replyBody = (if (code >= 400) c.errorStream else c.inputStream) ?: ByteArrayInputStream(ByteArray(0))
        return Reply(code, c.contentType, replyBody)
    }

    /** While on USB, refresh the Wi-Fi pairing data about once a minute. */
    private fun maybePair() {
        val now = System.currentTimeMillis()
        if (now - lastPair < 60_000) return
        lastPair = now
        background.execute {
            try {
                val c = URL("$USB_BASE/api/pair").openConnection() as HttpURLConnection
                c.connectTimeout = 800
                c.readTimeout = 3000
                val j = JSONObject(c.inputStream.bufferedReader().readText())
                val name = j.optString("pc")
                if (j.optBoolean("enabled")) {
                    // add or refresh this computer and make it the active one
                    val hosts = j.getJSONArray("hosts")
                    val pc = Pc(j.getString("fingerprint"), name, (0 until hosts.length()).map { hosts.getString(it) }, j.getInt("port"), j.getString("token"))
                    savePcs(pcs.filter { it.id != pc.id && !(name.isNotEmpty() && it.name == name) } + pc, pc.id)
                } else if (name.isNotEmpty()) {
                    // Wi-Fi was turned off on this computer: forget its pairing, keep the others
                    val rest = pcs.filter { it.name != name }
                    if (rest.size != pcs.size) savePcs(rest, rest.firstOrNull { it.id == activeId }?.id ?: rest.firstOrNull()?.id)
                }
            } catch (_: Exception) {
            }
        }
    }

    fun pairedPc(): String? = activePc()?.name

    private fun pinnedFactory(pin: String): SSLSocketFactory {
        val tm = object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = throw CertificateException()
            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                val fp = MessageDigest.getInstance("SHA-256").digest(chain[0].encoded).joinToString("") { "%02x".format(it) }
                if (!fp.equals(pin, ignoreCase = true)) throw CertificateException("certificate does not match the paired PC")
            }
            override fun getAcceptedIssuers(): Array<X509Certificate> = arrayOf()
        }
        return SSLContext.getInstance("TLS").apply { init(null, arrayOf(tm), SecureRandom()) }.socketFactory
    }

    companion object {
        private const val USB_BASE = "http://127.0.0.1:8765"
        /** The agent sends "state" every second; allow higher latency on slow links before dropping. */
        private const val STREAM_READ_TIMEOUT = 15000
    }
}
