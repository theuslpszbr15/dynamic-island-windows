package io.github.theuslpszbr15.dynamicisland

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.service.quicksettings.TileService
import android.speech.RecognizerIntent
import android.speech.tts.TextToSpeech
import android.widget.RemoteViews
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.util.Locale

/** Quick settings tile "Jarvis do PC": a small panel over whatever is on screen, already listening. */
class JarvisTileService : TileService() {
    override fun onClick() {
        val intent = JarvisQuickActivity.intent(this, voice = true)
        if (Build.VERSION.SDK_INT >= 34)
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
        else @Suppress("DEPRECATION") startActivityAndCollapse(intent)
    }
}

/** Home screen widget: a "Jarvis" button that opens the same panel, listening. */
class JarvisWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        val tap = PendingIntent.getActivity(context, 1, JarvisQuickActivity.intent(context, voice = true),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val views = RemoteViews(context.packageName, R.layout.widget_jarvis).apply { setOnClickPendingIntent(R.id.widget_jarvis, tap) }
        ids.forEach { manager.updateAppWidget(it, views) }
    }
}

/** The panel: ask the PC's Jarvis by voice or text without opening the app; the answer shows (and, asked by voice,
 * is spoken by the phone). Tapping outside closes it. */
class JarvisQuickActivity : ComponentActivity() {
    private var tts: TextToSpeech? = null
    private var speakId: String? = null

    private val listen = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        val said = result.data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull()?.trim().orEmpty()
        if (said.isNotEmpty()) ask(said, spoken = true)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val paired = PairingStore.load(this) != null
        // the link runs in LinkService; if Android stopped it, start it again (the question waits for the connection)
        if (paired && Link.client == null && !PairingStore.isPaused(this)) LinkService.start(this)
        val voice = savedInstanceState == null && intent.getBooleanExtra(EXTRA_VOICE, false)
        setContent {
            val state by Link.state.collectAsState()
            AppTheme {
                JarvisQuickPanel(
                    state = state, paired = paired, asked = asked,
                    onAsk = { ask(it, spoken = false) }, onListen = ::startListening,
                    onOpenApp = { startActivity(Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); finish() },
                    onClose = ::finish,
                )
                LaunchedEffect(state.jarvis) { speakAnswer(state.jarvis) }
            }
        }
        if (voice && paired) startListening()
    }

    /** The ids of the questions asked from this panel, oldest first. */
    private var asked by mutableStateOf(listOf<String>())

    private fun ask(text: String, spoken: Boolean) {
        val question = text.trim()
        if (question.isEmpty()) return
        val before = Link.state.value.jarvis.map { it.id }.toSet()
        if (!Link.askJarvis(question)) {
            pendingQuestion = question to spoken
            waitForLink()
            return
        }
        Link.state.value.jarvis.firstOrNull { it.id !in before }?.let { turn ->
            asked = asked + turn.id
            if (spoken) speakId = turn.id
        }
    }

    /** Asked while the link was still connecting: sent as soon as it connects. */
    private var pendingQuestion: Pair<String, Boolean>? = null

    override fun onResume() {
        super.onResume()
        waitForLink()
    }

    private fun waitForLink() {
        val pending = pendingQuestion ?: return
        if (Link.client != null) {
            pendingQuestion = null
            ask(pending.first, pending.second)
        } else window.decorView.postDelayed(::waitForLink, 500)
    }

    private fun startListening() {
        val intent = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            .putExtra(RecognizerIntent.EXTRA_PROMPT, "Fale com o Jarvis do PC")
        try { listen.launch(intent) }
        catch (_: android.content.ActivityNotFoundException) {
            android.widget.Toast.makeText(this, "Este celular não tem reconhecimento de voz", android.widget.Toast.LENGTH_SHORT).show()
        }
    }

    private fun speakAnswer(turns: List<JarvisTurn>) {
        val id = speakId ?: return
        val turn = turns.firstOrNull { it.id == id } ?: return
        if (turn.state != "done" && turn.state != "error") return
        speakId = null
        val text = turn.answer.take(TextToSpeech.getMaxSpeechInputLength() - 1)
        tts?.speak(text, TextToSpeech.QUEUE_FLUSH, null, id) ?: run {
            tts = TextToSpeech(this) { status ->
                if (status != TextToSpeech.SUCCESS) return@TextToSpeech
                tts?.language = Locale.forLanguageTag("pt-BR")
                tts?.speak(text, TextToSpeech.QUEUE_FLUSH, null, id)
            }
        }
    }

    override fun onDestroy() {
        tts?.shutdown()
        super.onDestroy()
    }

    companion object {
        const val EXTRA_VOICE = "voice"

        fun intent(context: Context, voice: Boolean) = Intent(context, JarvisQuickActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK)
            .putExtra(EXTRA_VOICE, voice)
    }
}

@Composable
fun JarvisQuickPanel(
    state: LinkUi,
    paired: Boolean,
    asked: List<String>,
    onAsk: (String) -> Unit,
    onListen: () -> Unit,
    onOpenApp: () -> Unit,
    onClose: () -> Unit,
) {
    var question by remember { mutableStateOf("") }
    val connected = state.status == LinkStatus.Connected
    val turns = state.jarvis.filter { it.id in asked }
    Box(
        Modifier.fillMaxSize().background(Color(0x99000000))
            .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null, onClick = onClose),
        contentAlignment = Alignment.BottomCenter,
    ) {
        Column(
            Modifier.fillMaxWidth().clip(RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp)).background(Ui.Card)
                // taps inside the panel don't close it
                .clickable(interactionSource = remember { MutableInteractionSource() }, indication = null) {}
                .navigationBarsPadding().imePadding().padding(16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Icon(painterResource(R.drawable.ms_auto_awesome), contentDescription = null, tint = Ui.Text, modifier = Modifier.size(22.dp))
                Column(Modifier.weight(1f)) {
                    Text("Jarvis do PC", color = Ui.Text, fontSize = 17.sp, fontWeight = FontWeight.SemiBold)
                    Text(
                        when {
                            !paired -> "Celular ainda não pareado com um PC"
                            connected -> "Conectado a ${state.desktop.ifEmpty { "seu PC" }}"
                            else -> "Conectando ao PC…"
                        },
                        color = if (connected) Ui.Muted else Ui.Warn, fontSize = 13.sp,
                    )
                }
                Text("Abrir app", color = Ui.Muted, fontSize = 13.sp, modifier = Modifier.clip(Ui.ButtonShape).clickable(onClick = onOpenApp).padding(8.dp))
            }
            if (!paired) {
                Text("Abra o app e leia o QR code da ilha no PC para usar o Jarvis por aqui.", color = Ui.Text, fontSize = 14.sp)
                return@Column
            }
            if (turns.isEmpty()) Text("Fale ou escreva: “me avisa quando o download acabar”, “acha o PDF da prova”, “toca minha playlist”.",
                color = Ui.Muted, fontSize = 14.sp)
            else Column(Modifier.heightIn(max = 320.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                turns.forEach { t ->
                    Text(t.question, color = Ui.Muted, fontSize = 14.sp)
                    Text(
                        when (t.state) {
                            "done", "error" -> t.answer
                            "thinking" -> "Pensando…"
                            else -> "Enviando…"
                        },
                        color = if (t.state == "error") Ui.Warn else Ui.Text, fontSize = 15.sp,
                    )
                }
            }
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = question, onValueChange = { question = it.take(2000) }, maxLines = 3,
                    placeholder = { Text("Pergunte ou peça algo") },
                    keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                    keyboardActions = KeyboardActions(onSend = { if (question.isNotBlank()) { onAsk(question); question = "" } }),
                    modifier = Modifier.weight(1f), shape = Ui.ButtonShape,
                )
                Box(
                    Modifier.size(52.dp).clip(Ui.ButtonShape).background(if (question.isBlank()) Ui.Raised else Ui.Text).clickable {
                        if (question.isNotBlank()) { onAsk(question); question = "" } else onListen()
                    },
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(painterResource(if (question.isBlank()) R.drawable.ms_mic else R.drawable.ms_send_fill),
                        contentDescription = if (question.isBlank()) "Falar" else "Enviar",
                        tint = if (question.isBlank()) Ui.Text else Ui.OnAction, modifier = Modifier.size(22.dp))
                }
            }
        }
    }
}
