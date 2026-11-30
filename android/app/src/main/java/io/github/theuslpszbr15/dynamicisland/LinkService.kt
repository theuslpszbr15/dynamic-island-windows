package io.github.theuslpszbr15.dynamicisland

import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.ScheduledExecutorService
import java.util.concurrent.TimeUnit

/**
 * Keeps the link to the PC open in the background so requests arrive as notifications. On Wi-Fi it tries the
 * PC's address, then asks the network where the PC went, then the relay (if the pairing has one); off Wi-Fi it
 * goes straight to the relay. While on the relay it keeps checking whether the PC is reachable directly again.
 */
class LinkService : Service() {
    @Volatile private var running = false
    @Volatile private var attempt = 0
    /** The last LAN try failed: the next one goes through the relay. */
    @Volatile private var relayNext = false
    /** The current client was closed on purpose to change route: reconnect at once. */
    @Volatile private var rerouting = false
    private val nudge = LinkedBlockingQueue<Unit>()
    private var worker: Thread? = null
    private var ticker: ScheduledExecutorService? = null
    private var networkCallback: ConnectivityManager.NetworkCallback? = null
    private var callReceiver: android.content.BroadcastReceiver? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        Notifications.createChannels(this)
        startForeground(Notifications.LINK_ID, Notifications.link(this, "Procurando o PC…"),
            ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        if (worker == null) {
            running = true
            worker = Thread(::loop, "link").apply { start() }
            ticker = Executors.newSingleThreadScheduledExecutor().apply {
                scheduleWithFixedDelay({ Link.ping() }, LinkClient.PING_EVERY_MS, LinkClient.PING_EVERY_MS, TimeUnit.MILLISECONDS)
                scheduleWithFixedDelay({
                    Link.pruneExpired(this@LinkService)
                    FileSender.pruneExpired(this@LinkService)
                }, 1, 1, TimeUnit.SECONDS)
                scheduleWithFixedDelay({ Link.sendBattery() }, BATTERY_EVERY_S, BATTERY_EVERY_S, TimeUnit.SECONDS)
                scheduleWithFixedDelay(::tryLanAgain, LAN_CHECK_MS, LAN_CHECK_MS, TimeUnit.MILLISECONDS)
            }
            watchNetwork()
            FileSender.load(this)
            BatteryWatcher.start(this)
            IslandOverlay.linkRunning(this, true)
        }
        // started again after "Ligações no PC" was turned on: the receiver comes in now
        if (callReceiver == null && Calls.enabled(this)) {
            callReceiver = Calls.receiver().also { try { Calls.register(this, it) } catch (_: Exception) {} }
        }
        return START_STICKY
    }

    private fun loop() {
        while (running) {
            if (PairingStore.isPaused(this)) break
            val pairing = PairingStore.load(this) ?: break
            val hasRelay = pairing.relay != null
            val route = if (hasRelay && (relayNext || !onLocalNetwork())) Route.Relay else Route.Lan
            relayNext = false
            rerouting = false
            Link.update { it.copy(pairing = pairing, status = LinkStatus.Connecting, message = null, viaRelay = false) }
            val client = LinkClient(pairing, "${Build.MANUFACTURER} ${Build.MODEL}".take(40), route,
                if (hasRelay) LinkClient.LAN_FIRST_TIMEOUT_MS else LinkClient.CONNECT_TIMEOUT_MS, AppUpdate.installed(this))
            Link.client = client
            try {
                client.run(listener)
                if (!running) break
                if (rerouting) continue
            } catch (e: AuthException) {
                Link.update { it.copy(status = LinkStatus.AuthFailed, message = e.message) }
                break
            } catch (e: Exception) {
                // stopped on purpose (pause / unpair): the UI already says so
                if (!running) break
                if (rerouting) continue
                Link.update { it.copy(status = LinkStatus.Offline, message = e.message) }
                if (route == Route.Lan) {
                    // The PC may just have a new address: ask the network before waiting to retry.
                    if (rediscover(pairing)) {
                        attempt = 0
                        continue
                    }
                    // not on this network (or not reachable on it): the relay, right away
                    if (hasRelay) {
                        relayNext = true
                        continue
                    }
                }
            } finally {
                Link.client = null
                client.close()
                // nothing can be answered without the PC (files the PC offered stay: they wait a day, and the PC
                // offers them again when the link is back)
                Link.state.value.approvals.forEach { Notifications.cancelApproval(this, it.fingerprint) }
                Link.update { it.copy(approvals = emptyList(), sessions = emptyList(), tray = emptyList(), pc = null) }
            }
            showStatus("Sem conexão com ${pairing.name}. Tentando de novo…")
            val wait = BACKOFF_MS[minOf(attempt++, BACKOFF_MS.lastIndex)]
            // a network change cuts the wait short
            try { nudge.clear(); nudge.poll(wait, TimeUnit.MILLISECONDS) } catch (_: InterruptedException) { break }
        }
        stopSelf()
    }

    /** True when the paired PC answered from a different address (saved, so the next try goes there). */
    private fun rediscover(pairing: Pairing): Boolean {
        val found = try { Discovery.find(pairing) } catch (_: Exception) { null } ?: return false
        if (found.host == pairing.host && found.port == pairing.port) return false
        PairingStore.save(this, found)
        return true
    }

    /** Wi-Fi or Ethernet: somewhere the PC could be on the same network. */
    private fun onLocalNetwork(): Boolean {
        val manager = getSystemService(ConnectivityManager::class.java) ?: return true
        val caps = manager.getNetworkCapabilities(manager.activeNetwork ?: return false) ?: return false
        return caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)
    }

    /** On the relay but the PC answers on this network: drop the relay and connect directly. */
    private fun tryLanAgain() {
        val client = Link.client ?: return
        if (client.route != Route.Relay || !onLocalNetwork() || rerouting) return
        val pairing = PairingStore.load(this) ?: return
        val found = try { Discovery.find(pairing) } catch (_: Exception) { null } ?: return
        if (found.host != pairing.host || found.port != pairing.port) PairingStore.save(this, found)
        reroute(client)
    }

    private fun reroute(client: LinkClient) {
        if (Link.client !== client) return
        rerouting = true
        client.close()
    }

    /** A new network: leave a LAN link that can't work anymore, look for the PC at once instead of waiting. */
    private fun watchNetwork() {
        val manager = getSystemService(ConnectivityManager::class.java) ?: return
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) = changed()
            override fun onLost(network: Network) = changed()
            override fun onCapabilitiesChanged(network: Network, caps: NetworkCapabilities) = changed()

            private fun changed() {
                nudge.offer(Unit)
                val client = Link.client ?: return
                val local = onLocalNetwork()
                if (client.route == Route.Lan && !local && PairingStore.load(this@LinkService)?.relay != null) reroute(client)
                else if (client.route == Route.Relay && local) ticker?.execute(::tryLanAgain)
            }
        }
        try {
            manager.registerDefaultNetworkCallback(callback)
            networkCallback = callback
        } catch (_: Exception) {}
    }

    private val listener = object : LinkClient.Listener {
        override fun onWelcome(desktop: String) {
            attempt = 0
            val viaRelay = Link.client?.route == Route.Relay
            Link.update { it.copy(status = LinkStatus.Connected, desktop = desktop, message = null, viaRelay = viaRelay) }
            showStatus(if (viaRelay) "Ligado a $desktop pela internet" else "Ligado a $desktop")
            // The PC sends its live offers right after this; one it doesn't send again is gone (taken elsewhere,
            // expired, the PC restarted).
            val before = Link.state.value.files.map { it.id }.toSet()
            synchronized(seen) { seen.clear() }
            if (before.isNotEmpty()) ticker?.schedule(Runnable {
                val gone = before - synchronized(seen) { seen.toSet() }
                gone.forEach(::dropOffer)
            }, OFFERS_AGAIN_MS, TimeUnit.MILLISECONDS)
            // and what the phone still wants to send is offered again
            Link.client?.let(FileSender::announce)
            Link.client?.let(IslandFilter::announce)
            Link.forgetBattery()
            ticker?.execute { Link.sendBattery() }
        }

        override fun onRelay(relay: String?, relayKey: String?) {
            val pairing = PairingStore.load(this@LinkService) ?: return
            if (pairing.relay == relay && pairing.relayKey == relayKey) return
            val updated = pairing.copy(relay = relay, relayKey = relayKey)
            PairingStore.save(this@LinkService, updated)
            Link.update { it.copy(pairing = updated) }
        }

        override fun onSessions(sessions: List<Session>) {
            val before = Link.state.value.sessions
            Link.update { it.copy(sessions = sessions) }
            Island.forget(sessions)
            SessionAlerts.settled(before, sessions).forEach { Notifications.cancelSessionAlert(this@LinkService, it) }
            SessionAlerts.changes(before, sessions).forEach { Notifications.showSessionAlert(this@LinkService, it) }
        }

        override fun onTray(items: List<TrayItem>) = Link.update { it.copy(tray = items) }

        override fun onFileOffer(offer: FileOffer) {
            synchronized(seen) { seen += offer.id }
            // offered again after a reconnection: already listed (and notified), keep when it first came
            if (Link.state.value.files.any { it.id == offer.id }) return
            if (Link.state.value.files.size >= MAX_FILE_OFFERS) return
            Link.update { s -> s.copy(files = s.files + offer) }
            Notifications.showFileOffer(this@LinkService, offer)
        }

        override fun onSendPending(id: String) = FileSender.movedToPending(this@LinkService, id)

        override fun onText(id: String, text: String) = Link.textFromPc(this@LinkService, id, text)

        override fun onSendAnswer(id: String, accepted: Boolean) = FileSender.answered(this@LinkService, id, accepted)

        override fun onFileCancel(id: String) = dropOffer(id)

        override fun onDiscord(event: DiscordEvent) = Island.discordEvent(event)

        override fun onFilter(off: List<String>, at: Long) {
            if (IslandFilter.fromPc(this@LinkService, off, at)) IslandOverlay.refresh(this@LinkService)
        }

        override fun onClip(text: String) = ClipSync.fromPc(this@LinkService, text)
        override fun onPcNotify(app: String, title: String, body: String) = Notifications.pcNotice(this@LinkService, app, title, body)
        override fun onJarvis(id: String, state: String, text: String) = Link.jarvisAnswer(id, state, text)
        override fun onRing() { Ringer.ring(this@LinkService) }

        override fun onWake(mac: String, broadcast: String) = Wake.save(this@LinkService, mac, broadcast)

        override fun onPcState(state: PcState) = Link.update { it.copy(pc = state) }

        override fun onAppVersion(code: Int, name: String, url: String) = AppUpdate.heard(this@LinkService, code, name, url)

        override fun onApproval(approval: Approval) {
            Link.update { s -> s.copy(approvals = s.approvals.filterNot { it.fingerprint == approval.fingerprint } + approval) }
            Notifications.showApproval(this@LinkService, approval)
        }

        override fun onResolved(fingerprint: String) {
            Link.update { s -> s.copy(approvals = s.approvals.filterNot { it.fingerprint == fingerprint }) }
            Notifications.cancelApproval(this@LinkService, fingerprint)
            Link.confirmed(this@LinkService, fingerprint)
        }
    }

    /** Offer ids the PC sent since the last welcome. */
    private val seen = HashSet<String>()

    private fun dropOffer(id: String) {
        if (Link.state.value.files.none { it.id == id }) return
        Link.update { s -> s.copy(files = s.files.filterNot { it.id == id }) }
        Notifications.cancelFile(this, id)
    }

    private fun showStatus(text: String) =
        NotificationManagerCompat.from(this).notify(Notifications.LINK_ID, Notifications.link(this, text))

    override fun onDestroy() {
        running = false
        IslandOverlay.linkRunning(this, false)
        ticker?.shutdownNow()
        networkCallback?.let { cb ->
            try { getSystemService(ConnectivityManager::class.java)?.unregisterNetworkCallback(cb) } catch (_: Exception) {}
        }
        networkCallback = null
        callReceiver?.let { try { unregisterReceiver(it) } catch (_: Exception) {} }
        callReceiver = null
        Link.client?.close()
        worker?.interrupt()
        worker = null
        super.onDestroy()
    }

    companion object {
        private val BACKOFF_MS = longArrayOf(2_000, 5_000, 10_000, 30_000, 60_000)
        /** How often a relay link checks whether the PC is reachable directly again. */
        private const val LAN_CHECK_MS = 60_000L
        /** How often the battery is checked for the PC (sent only when it changed). */
        private const val BATTERY_EVERY_S = 30L
        /** The PC keeps at most 20 offers at a time (they wait a day); more than that isn't a person dropping files. */
        private const val MAX_FILE_OFFERS = 20
        /** How long after welcome the PC's offers have to come again before the old ones are dropped. */
        private const val OFFERS_AGAIN_MS = 10_000L

        fun start(context: Context) =
            ContextCompat.startForegroundService(context, Intent(context, LinkService::class.java))

        fun stop(context: Context) = context.stopService(Intent(context, LinkService::class.java))
    }
}
