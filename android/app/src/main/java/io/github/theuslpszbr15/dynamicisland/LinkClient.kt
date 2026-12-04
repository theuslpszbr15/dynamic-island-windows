package io.github.theuslpszbr15.dynamicisland

import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.Closeable
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

data class Session(
    val id: String,
    val agent: String,
    val project: String,
    val state: String,
    val detail: String,
    val updatedAt: Long,
)

data class Approval(
    val fingerprint: String,
    val agent: String,
    val project: String,
    val command: String,
    val truncated: Boolean,
    /** Phone clock: the PC gives up after ~54 s, so the phone counts from when it heard. */
    val receivedAt: Long,
)

class AuthException(message: String) : IOException(message)

/** Something pinned in the PC's file tray. [icon] is a small PNG; the path never leaves the PC. */
data class TrayItem(val id: String, val name: String, val kind: String, val icon: ByteArray?) {
    override fun equals(other: Any?) = other is TrayItem && other.id == id && other.name == name
    override fun hashCode() = id.hashCode()
}

/** The PC wouldn't hand over the file (expired, busy, changed); [message] is for the person. */
class FileRefusedException(message: String) : IOException(message)

/** How a connection reaches the PC: straight over the local network, or through the relay. */
enum class Route { Lan, Relay }

/** What the remote control shows: the PC's song, volume and a pending shutdown (Unix ms, 0 = none). */
data class PcState(val title: String, val artist: String, val playing: Boolean, val volume: Int, val muted: Boolean, val shutdownAt: Long)

/**
 * One TLS connection to the PC (plain JVM code, so it can be tested off the phone). The PC's certificate is
 * accepted only if its SHA-256 is the one from the pairing QR code; then newline-delimited JSON. Through the
 * relay the TLS is the same, end to end: the relay only carries its bytes.
 */
class LinkClient(
    private val pairing: Pairing,
    private val device: String,
    val route: Route = Route.Lan,
    private val connectTimeoutMs: Int = CONNECT_TIMEOUT_MS,
    /** This app's versionCode, so the PC can say when a newer one exists. */
    private val appVersion: Int = 0,
) : Closeable {

    interface Listener {
        fun onWelcome(desktop: String)
        fun onSessions(sessions: List<Session>)
        fun onApproval(approval: Approval)
        fun onResolved(fingerprint: String)
        fun onTray(items: List<TrayItem>) {}
        fun onPong() {}
        /** The PC said which relay to use (null: none); only ever heard inside the pinned TLS. */
        fun onRelay(relay: String?, relayKey: String?) {}
        /** The PC wants to send files; nothing is downloaded until the person accepts. */
        fun onFileOffer(offer: FileOffer) {}
        /** A short text from the PC (shown with "Copiar"). */
        fun onText(id: String, text: String) {}
        /** The PC answered something the phone offered (accepted: send it now). */
        fun onSendAnswer(id: String, accepted: Boolean) {}
        /** The offer is gone (taken, declined elsewhere, expired). */
        fun onFileCancel(id: String) {}
        /** Nobody answered on the PC: what the phone offered waits in the island's Pendentes. */
        fun onSendPending(id: String) {}
        /** Someone joined or left the Discord call the PC's island is watching. */
        fun onDiscord(event: DiscordEvent) {}
        /** The PC's wired card and LAN broadcast address, for waking it up later (Wake-on-LAN). */
        fun onWake(mac: String, broadcast: String) {}
        /** Text copied on the PC (clipboard sync). */
        fun onClip(text: String) {}
        /** The PC's song, volume and shutdown timer, for the remote control. */
        fun onPcState(state: PcState) {}
        /** The app version built with the PC's island, and where to download it. */
        fun onAppVersion(code: Int, name: String, url: String) {}
        /** Which notices are switched off on the islands (kind names), and when that changed (Unix ms). */
        fun onFilter(off: List<String>, at: Long) {}
        /** A notification the PC's island showed (PC 1.9.4 and later). */
        fun onPcNotify(app: String, title: String, body: String) {}
        /** How a question for Jarvis is going: "thinking", "done" (the answer) or "error" (why). PC 1.9.18 and later. */
        fun onJarvis(id: String, state: String, text: String) {}
        /** "Achar o celular" on the PC: ring loudly. PC 1.9.33 and later. */
        fun onRing() {}
    }

    private val writeLock = Any()
    @Volatile private var pipe: Pipe? = null
    @Volatile private var output: OutputStream? = null
    @Volatile private var closed = false

    /** Connects and reads until the link drops (throws) or [close] is called (returns). */
    fun run(listener: Listener) {
        val context = SSLContext.getInstance("TLS")
        context.init(null, arrayOf(PinningTrustManager(pairing.fingerprint)), SecureRandom())
        val link = try {
            if (route == Route.Lan) openLan(context) else openRelay(context)
        } catch (e: Exception) {
            if (closed) return else throw e
        }
        output = link.output
        send(JSONObject().put("type", "hello").put("v", 1).put("token", pairing.token).put("device", device).put("app", appVersion))

        val input = link.input.buffered()
        while (!closed) {
            val line = readLine(input) ?: if (closed) return else throw EOFException("O PC fechou a conexão")
            val o = JSONObject(line)
            when (o.optString("type")) {
                "welcome" -> {
                    if (o.optInt("v") != 1) throw IOException("Versão diferente no PC; atualize os dois.")
                    // the PC answers every ping, so silence this long means the link is gone
                    link.setReadTimeout(if (route == Route.Relay) RELAY_READ_TIMEOUT_MS else READ_TIMEOUT_MS)
                    if (o.has("relay")) {
                        val relay = Pairing.relayOrigin(o.optString("relay"))
                        listener.onRelay(relay, if (relay == null) null else Pairing.relayKeyOrNull(o.optString("relayKey")))
                    }
                    o.optJSONObject("wake")?.let { listener.onWake(it.optString("mac"), it.optString("broadcast")) }
                    o.optJSONObject("android")?.let {
                        val url = it.optString("url")
                        if (it.optInt("code") > 0 && url.startsWith("https://github.com/"))
                            listener.onAppVersion(it.optInt("code"), it.optString("name").take(20), url)
                    }
                    listener.onWelcome(o.optString("desktop", pairing.name))
                }
                "error" -> if (o.optString("code") == "auth") throw AuthException(o.optString("message"))
                "sessions" -> {
                    val list = o.optJSONArray("sessions")
                    listener.onSessions((0 until (list?.length() ?: 0)).map { i ->
                        val s = list!!.getJSONObject(i)
                        Session(s.optString("id"), s.optString("agent"), s.optString("project"), s.optString("state"),
                            s.optString("detail"), s.optLong("updatedAt"))
                    })
                }
                "approval" -> listener.onApproval(Approval(
                    o.optString("fingerprint"), o.optString("agent"), o.optString("project"),
                    o.optString("command").take(MAX_COMMAND), o.optBoolean("truncated"), System.currentTimeMillis(),
                ))
                "approvalResolved" -> listener.onResolved(o.optString("fingerprint"))
                "tray" -> {
                    val list = o.optJSONArray("items")
                    listener.onTray((0 until (list?.length() ?: 0)).map { i ->
                        val t = list!!.getJSONObject(i)
                        val icon = t.optString("icon").takeIf { it.isNotEmpty() }?.let {
                            try { java.util.Base64.getDecoder().decode(it) } catch (_: IllegalArgumentException) { null }
                        }
                        TrayItem(t.optString("id"), t.optString("name").take(80), t.optString("kind", "file"), icon)
                    })
                }
                "pong" -> listener.onPong()
                "fileOffer" -> FileOffer.parse(o)?.let(listener::onFileOffer)
                "fileCancel" -> listener.onFileCancel(o.optString("id"))
                "text" -> {
                    val text = o.optString("text")
                    if (FileOffer.isId(o.optString("id")) && text.isNotEmpty() && text.length <= FileOffer.INLINE_TEXT_CHARS)
                        listener.onText(o.optString("id"), text)
                }
                "sendAccept", "sendDecline" -> if (FileOffer.isId(o.optString("id")))
                    listener.onSendAnswer(o.optString("id"), o.optString("type") == "sendAccept")
                "sendPending" -> if (FileOffer.isId(o.optString("id"))) listener.onSendPending(o.optString("id"))
                "discord" -> DiscordEvent.parse(o)?.let(listener::onDiscord)
                "filter" -> o.optJSONArray("off")?.takeIf { o.optLong("at") > 0 && it.length() <= MAX_FILTER }?.let { list ->
                    listener.onFilter((0 until list.length()).map { list.optString(it) }, o.optLong("at"))
                }
                "clip" -> o.optString("text").takeIf { it.isNotEmpty() && it.length <= MAX_CLIP }?.let(listener::onClip)
                "pcNotify" -> listener.onPcNotify(o.optString("app").take(60), o.optString("title").take(120), o.optString("body").take(400))
                "jarvis" -> o.optString("state").takeIf { it in setOf("thinking", "done", "error") }?.let { state ->
                    listener.onJarvis(o.optString("id").take(64), state, o.optString("text").take(MAX_JARVIS))
                }
                "pc" -> listener.onPcState(PcState(
                    o.optString("title").take(120), o.optString("artist").take(120), o.optBoolean("playing"),
                    o.optInt("volume").coerceIn(0, 100), o.optBoolean("muted"), o.optLong("shutdownAt"),
                ))
                "padState" -> o.optString("problem").take(120).let { problem ->
                    Link.update { it.copy(padProblem = problem.ifEmpty { null }) }
                }
                "ring" -> listener.onRing()
                "jarvisHistory" -> o.optJSONArray("turns")?.let { list ->
                    val turns = parseHistory(list)
                    Link.update { it.copy(pcJarvis = turns) }
                }
                "clipHistory" -> o.optJSONArray("items")?.let { list ->
                    val clips = (0 until minOf(list.length(), 40)).map { list.optString(it).take(MAX_CLIP) }.filter { it.isNotEmpty() }
                    Link.update { it.copy(pcClips = clips) }
                }
            }
        }
    }

    /** Where [fetch] puts each item: [open] a stream, then [keep] it once its size and hash check out, or [drop] it. */
    interface Sink {
        fun open(index: Int, item: OfferItem): OutputStream
        fun keep(index: Int, item: OfferItem)
        fun drop(index: Int, item: OfferItem)
        fun progress(done: Long) {}
    }

    /** Something the phone sends: what the PC accepted, and how to read it again. */
    class Outgoing(val item: OfferItem, val open: () -> InputStream)

    /**
     * Downloads an accepted batch on a connection of its own (same route, same pinned certificate, the token in a
     * "fetch" line instead of the hello). Every item must come with the size and SHA-256 from the offer, or it
     * throws; what was already kept stays, the item in progress is dropped.
     */
    fun fetch(offer: FileOffer, sink: Sink) = transfer("fetch", offer.id) { link, input ->
        var done = 0L
        offer.items.forEachIndexed { index, item ->
            val header = JSONObject(readLine(input) ?: throw EOFException("O PC fechou a conexão"))
            when (header.optString("type")) {
                "file" -> {}
                "error" -> throw refusal(header)
                else -> throw IOException("Resposta inesperada do PC")
            }
            if (header.optString("id") != offer.id || header.optInt("index", -1) != index || header.optLong("size", -1) != item.size ||
                header.optString("sha256") != item.sha256) throw IOException("O PC mandou outro arquivo")
            val out = sink.open(index, item)
            var kept = false
            try {
                val digest = MessageDigest.getInstance("SHA-256")
                val buffer = ByteArray(64 * 1024)
                var left = item.size
                while (left > 0) {
                    val n = input.read(buffer, 0, minOf(buffer.size.toLong(), left).toInt())
                    if (n == -1) throw EOFException("A conexão caiu no meio do arquivo")
                    digest.update(buffer, 0, n)
                    out.write(buffer, 0, n)
                    left -= n
                    done += n
                    sink.progress(done)
                }
                out.flush()
                out.close()
                if (!MessageDigest.isEqual(hex(digest.digest()).toByteArray(), item.sha256.toByteArray()))
                    throw IOException("O arquivo chegou diferente do que o PC ofereceu")
                sink.keep(index, item)
                kept = true
            } finally {
                if (!kept) { try { out.close() } catch (_: Exception) {}; sink.drop(index, item) }
            }
        }
    }

    /**
     * Sends a batch the PC accepted (sendAccept) on a connection of its own: "push", the PC answers "ready", then per
     * item a header and exactly its bytes; the PC checks each size and SHA-256 and answers "saved".
     */
    fun push(id: String, items: List<Outgoing>, progress: (Long) -> Unit = {}) = transfer("push", id) { link, input ->
        val ready = JSONObject(readLine(input) ?: throw EOFException("O PC fechou a conexão"))
        when (ready.optString("type")) {
            "ready" -> {}
            "error" -> throw refusal(ready)
            else -> throw IOException("Resposta inesperada do PC")
        }
        val out = link.output
        var done = 0L
        val buffer = ByteArray(16 * 1024)
        items.forEachIndexed { index, o ->
            send(JSONObject().put("type", "file").put("index", index).put("size", o.item.size).put("sha256", o.item.sha256))
            o.open().use { source ->
                var left = o.item.size
                while (left > 0) {
                    val n = source.read(buffer, 0, minOf(buffer.size.toLong(), left).toInt())
                    if (n == -1) throw EOFException("O arquivo acabou antes do esperado")
                    synchronized(writeLock) { out.write(buffer, 0, n) }
                    left -= n
                    done += n
                    progress(done)
                }
            }
            synchronized(writeLock) { out.flush() }
        }
        val saved = JSONObject(readLine(input) ?: throw EOFException("O PC fechou a conexão antes de confirmar"))
        if (saved.optString("type") != "saved" || !saved.optBoolean("ok")) throw IOException("O PC não conseguiu guardar os arquivos")
    }

    private fun refusal(o: JSONObject): IOException =
        if (o.optString("code") == "auth") AuthException(o.optString("message"))
        else FileRefusedException(o.optString("message").take(200).ifEmpty { "O PC recusou o envio." })

    /** A second connection for one batch, opened exactly like the link and closed when [body] ends. */
    private fun transfer(type: String, id: String, body: (Pipe, InputStream) -> Unit) {
        val context = SSLContext.getInstance("TLS")
        context.init(null, arrayOf(PinningTrustManager(pairing.fingerprint)), SecureRandom())
        val link = if (route == Route.Lan) openLan(context) else openRelay(context)
        try {
            output = link.output
            send(JSONObject().put("type", type).put("v", 1).put("token", pairing.token).put("id", id))
            link.setReadTimeout(FETCH_READ_TIMEOUT_MS)
            body(link, link.input)
        } finally {
            closed = true
            try { link.close() } catch (_: Exception) {}
        }
    }

    private fun openLan(context: SSLContext): Pipe {
        val (raw, host) = try { connectAny() } catch (e: IOException) { throw IOException(lanError(pairing, e), e) }
        val ssl = context.socketFactory.createSocket(raw, host, pairing.port, true) as SSLSocket
        return started(SocketPipe(ssl)) { ssl.startHandshake() }
    }

    private fun openRelay(context: SSLContext): Pipe {
        val relay = pairing.relay ?: throw IOException("Sem relay configurado")
        val wire = RelayWire.open(relay, pairing.room(), pairing.relayKey, RELAY_TIMEOUT_MS)
        val engine = context.createSSLEngine(pairing.host, pairing.port).apply { useClientMode = true }
        val tls = TlsPipe(engine, wire)
        return started(tls) { tls.handshake() }
    }

    /** Publishes [link] so [close] can reach it, then shakes hands (bounded by the hello timeout). */
    private fun started(link: Pipe, handshake: () -> Unit): Pipe {
        pipe = link
        if (closed) { link.close(); throw IOException("Fechado") }
        link.setReadTimeout(HELLO_TIMEOUT_MS)
        try {
            handshake()
        } catch (e: Exception) {
            try { link.close() } catch (_: Exception) {}
            throw e
        }
        return link
    }

    /** Tries the PC's addresses in order (LAN first, then the other network or the USB cable); the first that answers wins. */
    private fun connectAny(): Pair<Socket, String> {
        var first: IOException? = null
        for (host in pairing.hosts) {
            if (closed) break
            val raw = Socket()
            try {
                raw.connect(InetSocketAddress(host, pairing.port), connectTimeoutMs)
                return raw to host
            } catch (e: IOException) {
                try { raw.close() } catch (_: Exception) {}
                // the message the user sees is about the main address, not the cable fallback
                if (first == null) first = e
            }
        }
        throw first ?: IOException("Sem endereço do PC")
    }

    fun decide(fingerprint: String, allow: Boolean) =
        send(JSONObject().put("type", "decision").put("fingerprint", fingerprint).put("decision", if (allow) "allow" else "deny"))

    fun ping() = send(JSONObject().put("type", "ping"))

    @Volatile private var lastPing = 0L

    /** Pings the PC if it is time: every [PING_EVERY_MS] on the LAN, every [RELAY_PING_EVERY_MS] through the relay
     * (each ping there wakes the relay up; the relay's own keepalive needs nothing from here). True if it sent one. */
    fun pingIfDue(now: Long = System.currentTimeMillis()): Boolean {
        if (now - lastPing < pingEvery(route)) return false
        lastPing = now
        ping()
        return true
    }

    /** Opens a tray item on the PC (only ids the PC sent; it looks the path up itself). */
    fun open(id: String) = send(JSONObject().put("type", "open").put("id", id))

    /** Text copied on the phone goes to the PC's clipboard. */
    fun clip(text: String) = send(JSONObject().put("type", "clip").put("text", text))

    /** Text dictated on the phone, typed where the person is on the PC. */
    fun type(text: String) = send(JSONObject().put("type", "type").put("text", text.take(2000)))

    fun jarvis(id: String, text: String) = send(JSONObject().put("type", "jarvis").put("id", id).put("text", text.take(2000)))

    /** The phone's battery, for the PC's island (level 0-100). */
    fun battery(level: Int, charging: Boolean) =
        send(JSONObject().put("type", "battery").put("level", level.coerceIn(0, 100)).put("charging", charging))

    /** Remote control: play, next, prev, volup, voldown, mute, lock, shutdown (in [minutes]), cancelShutdown. */
    fun remote(action: String, minutes: Int = 0) =
        send(JSONObject().put("type", "remote").put("action", action).apply { if (minutes > 0) put("minutes", minutes) })

    /** A call on the phone: ringing (with who, if known), offhook or idle. */
    fun call(state: String, name: String, number: String) =
        send(JSONObject().put("type", "call").put("state", state).put("name", name.take(64)).put("number", number.take(32)))

    /** Touchpad: moves the PC's pointer by (dx, dy) of its pixels. */
    fun mouse(dx: Int, dy: Int) = send(JSONObject().put("type", "mouse").put("dx", dx).put("dy", dy))

    /** [button]: left, right or middle; [act]: click, double, down or up. */
    fun button(button: String, act: String) = send(JSONObject().put("type", "button").put("button", button).put("act", act))

    /** The wheel: 120 = a notch, positive scrolls up. */
    fun scroll(dy: Int) = send(JSONObject().put("type", "scroll").put("dy", dy))

    /** A key the PC knows by name (enter, backspace, left, f5, shift+f5…). */
    fun key(name: String) = send(JSONObject().put("type", "key").put("key", name))

    /** Typed on the phone's keyboard: the PC types it as keystrokes where the focus is. */
    fun text(text: String) = send(JSONObject().put("type", "text").put("text", text.take(200)))

    /** One frame of the game controller (see [Gamepad.frame]). */
    fun pad(frame: JSONObject) = send(frame)

    /** Which notices are switched off on the island (kind names) and when that last changed; the newest change wins. */
    fun filter(off: List<String>, at: Long) =
        send(JSONObject().put("type", "filter").put("off", org.json.JSONArray(off)).put("at", at))

    fun declineFile(id: String) = send(JSONObject().put("type", "fileDecline").put("id", id))

    /** Tells the PC whether the files arrived whole (saved) or not. */
    fun fileDone(id: String, ok: Boolean) = send(JSONObject().put("type", "fileDone").put("id", id).put("ok", ok))

    /** Asks the PC to accept files (names, sizes, hashes); it answers sendAccept / sendDecline, or sendPending when
     * nobody clicks. [pending]: offered before and still waiting (sent again on each connection). */
    fun sendOffer(id: String, items: List<OfferItem>, pending: Boolean = false) = send(JSONObject().put("type", "sendOffer").put("id", id)
        .put("items", org.json.JSONArray().apply {
            items.forEach { put(JSONObject().put("name", it.name).put("size", it.size).put("sha256", it.sha256).apply { if (it.isText) put("text", true) }) }
        }).apply { if (pending) put("pending", true) })

    /** Asks the PC to accept a short text (it goes along; the PC copies it once the person clicks). */
    fun sendText(id: String, text: String, pending: Boolean = false) =
        send(JSONObject().put("type", "sendOffer").put("id", id).put("text", text).apply { if (pending) put("pending", true) })

    /** Takes back something offered (Cancelar in Pendentes). */
    fun sendCancel(id: String) = send(JSONObject().put("type", "sendCancel").put("id", id))

    private fun send(message: JSONObject) {
        synchronized(writeLock) {
            val out = output ?: throw IOException("Sem conexão")
            out.write((message.toString() + "\n").toByteArray(Charsets.UTF_8))
            out.flush()
        }
    }

    override fun close() {
        closed = true
        try { send(JSONObject().put("type", "bye")) } catch (_: Exception) {}
        try { pipe?.close() } catch (_: Exception) {}
    }

    private fun readLine(input: InputStream): String? {
        val line = ByteArrayOutputStream()
        while (true) {
            val b = input.read()
            if (b == -1) return null
            if (b == '\n'.code) return line.toString(Charsets.UTF_8.name()).trimEnd('\r')
            line.write(b)
            if (line.size() > MAX_LINE) throw IOException("Mensagem grande demais")
        }
    }

    companion object {
        const val CONNECT_TIMEOUT_MS = 5_000
        /** On Wi-Fi with a relay to fall back on, the LAN gets less time before the phone moves on. */
        const val LAN_FIRST_TIMEOUT_MS = 2_000
        const val RELAY_TIMEOUT_MS = 10_000
        const val HELLO_TIMEOUT_MS = 10_000
        const val READ_TIMEOUT_MS = 70_000
        /** While a file comes in, this long without a byte means the transfer is stuck. */
        const val FETCH_READ_TIMEOUT_MS = 30_000
        const val PING_EVERY_MS = 20_000L
        /** Through the relay the link's own ping is rare: about every 5 minutes, with the read timeout a bit longer. */
        const val RELAY_PING_EVERY_MS = 300_000L
        const val RELAY_READ_TIMEOUT_MS = 360_000
        const val MAX_LINE = 64 * 1024

        fun pingEvery(route: Route) = if (route == Route.Relay) RELAY_PING_EVERY_MS else PING_EVERY_MS

        /** The PC's conversation: at most [MAX_HISTORY] messages, each cut to [MAX_JARVIS]. */
        fun parseHistory(list: org.json.JSONArray): List<PcTurn> =
            (0 until minOf(list.length(), MAX_HISTORY)).mapNotNull { i ->
                val t = list.optJSONObject(i) ?: return@mapNotNull null
                t.optString("t").take(MAX_JARVIS).takeIf { it.isNotBlank() }?.let { PcTurn(t.optBoolean("u"), it) }
            }

        const val MAX_HISTORY = 120
        const val MAX_COMMAND = 500
        /** More names than there are kinds is not our list. */
        const val MAX_FILTER = 32
        /** Same limit as the PC's PhoneLink.MaxClipChars. */
        const val MAX_CLIP = 16_000
        const val MAX_JARVIS = 8000

        /** Why the PC's address didn't answer, in words that say what to check. */
        fun lanError(pairing: Pairing, e: IOException): String {
            val where = "${pairing.host}:${pairing.port}"
            val text = e.message.orEmpty()
            return when {
                "ECONNREFUSED" in text || "refused" in text.lowercase() ->
                    "O PC recusou a conexão em $where: a ilha está aberta, com o celular ligado nas configurações?"
                e is java.net.SocketTimeoutException || "ETIMEDOUT" in text || "EHOSTUNREACH" in text ||
                    "timed out" in text.lowercase() ->
                    "O PC não respondeu em $where: confira o firewall do Windows (rede \"Pública\" bloqueia) " +
                        "e se o celular está na mesma rede"
                "ENETUNREACH" in text -> "Sem rede até $where"
                else -> "Não consegui chegar em $where ($text)"
            }
        }

        fun sha256Hex(bytes: ByteArray): String = hex(MessageDigest.getInstance("SHA-256").digest(bytes))

        fun hex(bytes: ByteArray): String = bytes.joinToString("") { "%02x".format(it) }
    }
}

/** Trusts exactly one certificate: the PC's, pinned at pairing. No CA, no host name. */
class PinningTrustManager(private val expected: String) : X509TrustManager {
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val leaf = chain?.firstOrNull() ?: throw CertificateException("Sem certificado")
        val actual = LinkClient.sha256Hex(leaf.encoded)
        if (!MessageDigest.isEqual(actual.toByteArray(), expected.toByteArray()))
            throw CertificateException("Este não é o PC pareado (certificado diferente)")
    }

    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) =
        throw CertificateException("Não usado")

    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
}
