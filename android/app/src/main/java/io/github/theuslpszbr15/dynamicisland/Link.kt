package io.github.theuslpszbr15.dynamicisland

import android.content.Context
import android.os.Handler
import android.os.Looper
import android.widget.Toast
import androidx.core.app.NotificationManagerCompat
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors

enum class LinkStatus { Unpaired, Connecting, Connected, Offline, AuthFailed, Paused }

/** A question asked to the PC's Jarvis from the phone. [state]: "sent", "thinking", "done" or "error". */
data class JarvisTurn(val id: String, val question: String, val answer: String = "", val state: String = "sent")

/** One message of the PC's Jarvis conversation (PC and phone), as the PC keeps it. */
data class PcTurn(val user: Boolean, val text: String)

data class LinkUi(
    val pairing: Pairing? = null,
    val status: LinkStatus = LinkStatus.Unpaired,
    val desktop: String = "",
    val message: String? = null,
    val sessions: List<Session> = emptyList(),
    val approvals: List<Approval> = emptyList(),
    val tray: List<TrayItem> = emptyList(),
    /** Files the PC offered and the person hasn't answered yet. */
    val files: List<FileOffer> = emptyList(),
    /** Connected through the relay (away from the PC's network). */
    val viaRelay: Boolean = false,
    /** Notifications are off, so requests would arrive silently (the app shows how to turn them on). */
    val notificationsOff: Boolean = false,
    /** Which tab opens first (screenshots). */
    val initialTab: Int = 0,
    /** The PC's song, volume and shutdown timer (remote control); null until the PC says. */
    val pc: PcState? = null,
    /** A newer app than this one exists (the PC said so); null when up to date. */
    val update: AppUpdate.Available? = null,
    /** The questions to the PC's Jarvis since the app opened, newest last. */
    val jarvis: List<JarvisTurn> = emptyList(),
    /** The PC's whole Jarvis conversation, oldest first (PC 1.9.33 and later; null: the PC didn't send it). */
    val pcJarvis: List<PcTurn>? = null,
    /** "Achar o celular": the phone is ringing (the app shows a big Parar). */
    val ringing: Boolean = false,
    /** Why the PC's virtual game controller doesn't work (no driver, switched off), or null. */
    val padProblem: String? = null,
    /** The PC's clipboard history, newest first (PC 1.9.41 and later; null: the PC didn't send it). */
    val pcClips: List<String>? = null,
)

/** What the UI and the notifications show; the service feeds it, the UI answers through it. */
object Link {
    /** The PC stops waiting after 54 s; the phone stops offering a little before. */
    const val APPROVAL_WINDOW_MS = 50_000L
    /** How long the PC has to say it applied an answer (it sends approvalResolved right away). */
    const val CONFIRM_WAIT_MS = 6_000L

    private val _state = MutableStateFlow(LinkUi())
    val state: StateFlow<LinkUi> = _state

    @Volatile var client: LinkClient? = null
    private val io = Executors.newSingleThreadExecutor()
    /** Answers sent and not yet confirmed by the PC: fingerprint → allow. */
    private val sent = ConcurrentHashMap<String, Boolean>()
    private val main by lazy { Handler(Looper.getMainLooper()) }

    fun update(change: (LinkUi) -> LinkUi) = _state.update(change)

    /** Stops looking for the PC (and stays stopped after a restart) but keeps the pairing. */
    fun pause(context: Context) {
        PairingStore.setPaused(context, true)
        LinkService.stop(context)
        _state.value.approvals.forEach { Notifications.cancelApproval(context, it.fingerprint) }
        _state.value.files.forEach { Notifications.cancelFile(context, it.id) }
        update { it.copy(status = LinkStatus.Paused, message = null, approvals = emptyList(), sessions = emptyList(), tray = emptyList(),
            files = emptyList()) }
    }

    fun resume(context: Context) {
        PairingStore.setPaused(context, false)
        update { it.copy(status = LinkStatus.Connecting, message = null) }
        LinkService.start(context)
    }

    fun pruneExpired(context: Context) {
        val now = System.currentTimeMillis()
        val stale = _state.value.files.filter { now - it.receivedAt > FileOffer.WINDOW_MS }
        if (stale.isNotEmpty()) {
            update { s -> s.copy(files = s.files - stale.toSet()) }
            stale.forEach { Notifications.cancelFile(context, it.id) }
        }
        val expired = _state.value.approvals.filter { now - it.receivedAt > APPROVAL_WINDOW_MS }
        if (expired.isEmpty()) return
        update { s -> s.copy(approvals = s.approvals - expired.toSet()) }
        expired.forEach { Notifications.cancelApproval(context, it.fingerprint) }
    }

    /** Allow must come through the screen lock check (see MainActivity); Deny needs nothing. */
    fun decide(context: Context, fingerprint: String, allow: Boolean) {
        val app = context.applicationContext
        val approval = _state.value.approvals.firstOrNull { it.fingerprint == fingerprint }
        if (approval == null) {
            NotificationManagerCompat.from(app).cancel(Notifications.approvalId(fingerprint))
            tell(app, "Esse pedido já expirou ou foi respondido no PC.")
            return
        }
        if (allow && approval.truncated) return
        update { s -> s.copy(approvals = s.approvals.filterNot { it.fingerprint == fingerprint }) }
        NotificationManagerCompat.from(app).cancel(Notifications.approvalId(fingerprint))
        val c = client ?: return tell(app, "Sem conexão com o PC: a resposta não chegou. Responda no terminal.")
        sent[fingerprint] = allow
        io.execute {
            try {
                c.decide(fingerprint, allow)
            } catch (_: Exception) {
                if (sent.remove(fingerprint) != null) tell(app, "A conexão caiu: a resposta não chegou ao PC. Responda no terminal.")
                return@execute
            }
            main.postDelayed({
                if (sent.remove(fingerprint) != null) tell(app, "O PC não confirmou a resposta (talvez o pedido tenha expirado). Confira no terminal.")
            }, CONFIRM_WAIT_MS)
        }
    }

    /** The PC dropped a request; if it was one we answered, our answer is what closed it. */
    fun confirmed(context: Context, fingerprint: String) {
        val allow = sent.remove(fingerprint) ?: return
        tell(context.applicationContext, if (allow) "Permitido no PC" else "Negado no PC")
    }

    private fun tell(context: Context, text: String) {
        main.post { Toast.makeText(context, text, Toast.LENGTH_SHORT).show() }
    }

    fun open(item: TrayItem) {
        val c = client ?: return
        io.execute {
            try { c.open(item.id) } catch (_: Exception) {}
        }
    }

    /** Remote control (lock and shutdown come through the screen lock check, see MainActivity). */
    fun remote(action: String, minutes: Int = 0) {
        val c = client ?: return
        io.execute {
            try { c.remote(action, minutes) } catch (_: Exception) {}
        }
    }

    /** Text dictated on the phone: the PC types it where the person is. False when no PC is connected. */
    fun type(text: String): Boolean {
        val c = client ?: return false
        io.execute {
            try { c.type(text) } catch (_: Exception) {}
        }
        return true
    }

    /** Asks the PC's Jarvis; the answer arrives in [LinkUi.jarvis]. False when no PC is connected. */
    fun askJarvis(question: String): Boolean {
        val c = client ?: return false
        val id = FileOffer.newId()
        update { s -> s.copy(jarvis = (s.jarvis + JarvisTurn(id, question.take(2000))).takeLast(MAX_JARVIS_TURNS)) }
        io.execute {
            try { c.jarvis(id, question) } catch (_: Exception) { jarvisAnswer(id, "error", "A conexão caiu. Tente de novo.") }
        }
        // an older island doesn't know the question and never says "thinking"
        main.postDelayed({
            if (_state.value.jarvis.any { it.id == id && it.state == "sent" })
                jarvisAnswer(id, "error", "O PC não respondeu. Atualize a ilha no PC (versão 1.9.18 ou mais nova).")
        }, JARVIS_ACK_MS)
        return true
    }

    fun jarvisAnswer(id: String, state: String, text: String) =
        update { s -> s.copy(jarvis = s.jarvis.map { if (it.id == id) it.copy(state = state, answer = text) else it }) }

    private const val MAX_JARVIS_TURNS = 20
    private const val JARVIS_ACK_MS = 12_000L

    /** The last battery reading the PC heard (level, charging); null: send on the next try. */
    @Volatile private var batterySent: Pair<Int, Boolean>? = null

    /** A new connection: the PC hasn't heard the battery yet. */
    fun forgetBattery() { batterySent = null }

    /** Tells the PC the phone's battery when it changed (the island shows it and warns at 20% and 10%). */
    fun sendBattery() {
        val c = client ?: return
        val b = BatteryWatcher.state.value ?: return
        val now = b.percent to b.charging
        if (now == batterySent) return
        batterySent = now
        io.execute {
            try { c.battery(b.percent, b.charging) } catch (_: Exception) { batterySent = null }
        }
    }

    fun sendFilter(off: List<String>, at: Long) {
        val c = client ?: return
        io.execute {
            try { c.filter(off, at) } catch (_: Exception) {}
        }
    }

    fun sendClip(text: String) {
        val c = client ?: return
        io.execute {
            try { c.clip(text) } catch (_: Exception) {}
        }
    }

    fun call(state: String, name: String, number: String) {
        val c = client ?: return
        io.execute {
            try { c.call(state, name, number) } catch (_: Exception) {}
        }
    }

    /** "Aceitar" on the notification (the phone must be unlocked): download on a connection of its own, the same
     * way the link reaches the PC right now (Wi-Fi directly, or the relay). */
    fun acceptFile(context: Context, id: String, take: FileReceiver.Take = FileReceiver.Take.Default) {
        val app = context.applicationContext
        val offer = _state.value.files.firstOrNull { it.id == id }
        Notifications.cancelFile(app, id)
        if (offer == null) return tell(app, "Esse envio já expirou. Mande de novo pelo PC.")
        val c = client
        val pairing = _state.value.pairing
        if (c == null || pairing == null) return tell(app, "Sem conexão com o PC agora. Mande de novo quando ligar.")
        // Too big for the relay: the offer stays, so it can still be taken once on the PC's Wi-Fi.
        if (!FileOffer.fitsRoute(offer.totalBytes, c.route)) return tell(app, FileOffer.RELAY_TOO_BIG)
        update { s -> s.copy(files = s.files.filterNot { it.id == id }) }
        FileReceiver.receive(app, pairing, c.route, offer, take)
    }

    /** Short texts from the PC, by id, until "Copiar" (kept only in memory, at most a few). */
    private val texts = object : LinkedHashMap<String, String>() {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, String>?) = size > 5
    }

    fun textFromPc(context: Context, id: String, text: String) {
        synchronized(texts) { texts[id] = text }
        History.add(context, TransferRecord(id, System.currentTimeMillis(), sent = false, title = "Texto",
            bytes = text.toByteArray(Charsets.UTF_8).size.toLong(), count = 1, status = "Recebido", text = text))
        Notifications.showText(context, id, text)
    }

    fun copyText(context: Context, id: String) {
        val app = context.applicationContext
        Notifications.cancelFile(app, id)
        val text = synchronized(texts) { texts.remove(id) } ?: return tell(app, "Esse texto já não está mais aqui.")
        FileReceiver.copy(app, text)
        tell(app, "Texto copiado")
    }

    fun declineFile(context: Context, id: String) {
        Notifications.cancelFile(context.applicationContext, id)
        update { s -> s.copy(files = s.files.filterNot { it.id == id }) }
        val c = client ?: return
        io.execute {
            try { c.declineFile(id) } catch (_: Exception) {}
        }
    }

    fun fileDone(id: String, ok: Boolean) {
        val c = client ?: return
        io.execute {
            try { c.fileDone(id, ok) } catch (_: Exception) {}
        }
    }

    /** Called every [LinkClient.PING_EVERY_MS]; the client decides whether a ping is due on its route. */
    fun ping() {
        val c = client ?: return
        io.execute {
            try { c.pingIfDue() } catch (_: Exception) {}
        }
    }
}
