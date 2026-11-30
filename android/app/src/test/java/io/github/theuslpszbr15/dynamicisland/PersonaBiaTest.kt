package io.github.theuslpszbr15.dynamicisland

import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performImeAction
import androidx.compose.ui.test.performTextInput
import androidx.compose.ui.test.performTextClearance
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.test.click
import androidx.compose.runtime.setValue
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Assume.assumeTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import org.robolectric.shadows.ShadowLooper
import org.robolectric.shadows.ShadowToast
import java.io.File

/** createComposeRule starts an empty ComponentActivity; the release unit tests' manifest doesn't list it, so it is
 * added to Robolectric's package manager first. */
class TestActivity : org.junit.rules.ExternalResource() {
    override fun before() {
        val app = androidx.test.core.app.ApplicationProvider.getApplicationContext<android.app.Application>()
        val component = android.content.ComponentName(app, androidx.activity.ComponentActivity::class.java)
        val packages = org.robolectric.Shadows.shadowOf(app.packageManager)
        packages.addActivityIfNotPresent(component)
        packages.addIntentFilterForActivity(component, android.content.IntentFilter(android.content.Intent.ACTION_MAIN).apply {
            addCategory(android.content.Intent.CATEGORY_LAUNCHER)
        })
    }
}

/**
 * Tester agent "Bia, 24, usa mais o celular que o PC": goes through the phone app the way a person does (taps the tabs,
 * searches the Jarvis conversation, copies, asks, stops the ring, the touchpad's Copiar/Colar, the settings), one step
 * at a time, writing what happened and a picture of each screen to app/build/personas/. A failed step is logged, not
 * fatal, so the log shows everything. PERSONA_RUN=1 turns it on.
 */
@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h891dp-night-xxhdpi")
class PersonaBiaTest {
    @get:Rule(order = 0) val activity = TestActivity()
    @get:Rule(order = 1) val compose = createComposeRule()

    private val pairing = Pairing("192.168.0.12", 47900, "a".repeat(64), "abcDEF0123456789_-xyz", "PC-DA-BIA")
    private val out = File("build/personas").apply { mkdirs() }
    private val log = StringBuilder("# Bia, 24, usa mais o celular que o PC\n\nTesta o app do celular tocando nas telas como uma pessoa.\n\n")
    private var step = 0
    private var ok = 0
    private var bad = 0
    // what the robot window (tools/robo.ps1) prints as it goes: time|kind|text
    private val live = File(out, "bia.live.log")
    private fun say(kind: String, text: String) =
        live.appendText("%tT|%s|%s\n".format(java.util.Date(), kind, text.replace('\n', ' ')))

    private fun step(what: String, block: () -> Unit) {
        step++
        say("voce", "$step. $what")
        val result = runCatching { block(); ShadowLooper.idleMainLooper(); compose.waitForIdle() }
        if (result.isSuccess) { ok++; log.append("- ✓ $step. $what\n"); say("ok", "funcionou") }
        else {
            bad++
            val why = result.exceptionOrNull()?.message?.lineSequence()?.firstOrNull()?.take(200)
            log.append("- ✗ $step. $what — $why\n")
            say("erro", why ?: "falhou")
        }
        runCatching { compose.onRoot().captureRoboImage("build/personas/bia-%02d.png".format(step)) }
    }

    private fun note(text: String) { log.append("  - $text\n"); say("pc", text) }

    @Test fun bia() {
        assumeTrue("PERSONA_RUN not set", System.getenv("PERSONA_RUN") == "1")
        say("inicio", "Bia, 24, usa mais o celular que o PC")
        val context = androidx.test.core.app.ApplicationProvider.getApplicationContext<android.content.Context>()
        Setup.finish(context)
        Link.update {
            LinkUi(pairing = pairing, status = LinkStatus.Connected, desktop = "PC-DA-BIA", initialTab = 1,
                pcJarvis = listOf(
                    PcTurn(true, "escreve uma receita de bolo de cenoura no bloco de notas"),
                    PcTurn(false, "Pronto, a receita de bolo de cenoura está no Bloco de Notas."),
                    PcTurn(true, "que horas é a daily?"),
                    PcTurn(false, "A Daily é às 9h30."),
                ))
        }
        compose.setContent {
            val state by Link.state.collectAsState()
            CompositionLocalProvider(LocalStill provides true) {
                AppTheme { AppScreen(state, null, null, {}, {}, {}, {}, {}, {}, {}, {}, {}, {}) }
            }
        }

        step("Abre o app ligado ao PC e vê o nome do PC") { compose.onNodeWithText("PC-DA-BIA").assertIsDisplayed() }
        step("Toca na aba Jarvis") { compose.onNodeWithText("Jarvis").performClick() }
        step("Vê a conversa que teve no PC") { compose.onNodeWithText("A Daily é às 9h30.").assertIsDisplayed() }
        step("Abre a busca pela lupa") { compose.onNodeWithContentDescription("Buscar na conversa").performClick() }
        step("Busca \"RECEITA\" (maiúsculas, sem acento)") {
            compose.onNode(hasSetTextAction() and androidx.compose.ui.test.hasText("Buscar na conversa")).performTextInput("RECEITA")
            compose.onNodeWithText("Pronto, a receita de bolo de cenoura está no Bloco de Notas.").assertIsDisplayed()
            check(compose.onAllNodesWithText("A Daily é às 9h30.").fetchSemanticsNodes().isEmpty()) { "a busca mostrou o que não tinha receita" }
        }
        step("Busca algo que não existe") {
            compose.onNode(hasSetTextAction() and androidx.compose.ui.test.hasText("RECEITA")).performTextClearance()
            compose.onNode(hasSetTextAction() and androidx.compose.ui.test.hasText("Buscar na conversa")).performTextInput("pizza")
            compose.onNodeWithText("Nada encontrado para “pizza”.").assertIsDisplayed()
        }
        step("Fecha a busca e copia uma resposta") {
            compose.onNodeWithContentDescription("Buscar na conversa").performClick()
            compose.onAllNodesWithText("Copiar")[0].performClick()
            note("aviso na tela: ${ShadowToast.getTextOfLatestToast()}")
        }
        step("Escreve uma pergunta e manda pelo teclado") {
            compose.onNode(hasSetTextAction() and androidx.compose.ui.test.hasText("Pergunte ou peça algo")).performTextInput("toca minha playlist")
            compose.onNodeWithContentDescription("Enviar").assertIsDisplayed()
            compose.onNode(hasSetTextAction() and androidx.compose.ui.test.hasText("toca minha playlist")).performImeAction()
            note("o app disse: ${ShadowToast.getTextOfLatestToast()} (sem PC de verdade neste teste)")
        }
        step("O PC manda tocar o celular: aparece o aviso grande") {
            Link.update { it.copy(ringing = true) }
            compose.onNodeWithText("O PC está procurando este celular").assertIsDisplayed()
        }
        step("Toca no aviso para parar") {
            compose.onNodeWithText("O PC está procurando este celular").performClick()
            ShadowLooper.idleMainLooper()
            check(!Link.state.value.ringing) { "continuou tocando" }
        }
        step("Vai na aba Controle") { compose.onNodeWithText("Controle").performClick() }
        step("Abre os Ajustes pela engrenagem") { compose.onNodeWithContentDescription("Ajustes").performClick() }
        step("Procura os PCs salvos") {
            val saved = compose.onAllNodesWithText("PCs salvos").fetchSemanticsNodes().isNotEmpty()
            note(if (saved) "aparece a lista de PCs salvos" else "sem outros PCs salvos, o cartão não aparece (esperado com um PC só)")
        }
        step("Volta") { compose.onNodeWithContentDescription("Voltar").performClick() }

        log.append("\n**Resultado:** $ok de $step passos funcionaram, $bad falharam.\n")
        File(out, "bia.md").writeText(log.toString())
        say("avaliacao", "$ok de $step passos funcionaram, $bad falharam")
        say("fim", File(out, "bia.md").absolutePath)
        println(log)
    }
}

/** Bia on the touchpad screen: Copiar and Colar are there and tapping them doesn't break anything without a PC. */
@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h891dp-night-xxhdpi")
class PersonaBiaQuickTest {
    @get:Rule(order = 0) val activity = TestActivity()
    @get:Rule(order = 1) val compose = createComposeRule()

    /** Bia opens "Jarvis do PC" from the quick settings tile while on another app: asks by text, sees the answer, closes. */
    @Test fun quickPanel() {
        assumeTrue("PERSONA_RUN not set", System.getenv("PERSONA_RUN") == "1")
        val out = File("build/personas").apply { mkdirs() }
        val live = File(out, "bia.live.log")
        fun say(kind: String, text: String) = live.appendText("%tT|%s|%s\n".format(java.util.Date(), kind, text.replace('\n', ' ')))
        val log = StringBuilder("# Bia usa o Jarvis pelo bloco rápido (sem abrir o app)\n\n")
        var ok = 0
        var step = 0
        var closed = false
        var asked by androidx.compose.runtime.mutableStateOf(listOf<String>())
        Link.update { LinkUi(status = LinkStatus.Connected, desktop = "PC-DA-BIA") }
        compose.setContent {
            val state by Link.state.collectAsState()
            AppTheme {
                JarvisQuickPanel(state, paired = true, asked = asked, onAsk = { q ->
                    val id = "q${asked.size + 1}"
                    Link.update { it.copy(jarvis = it.jarvis + JarvisTurn(id, q, "", "thinking")) }
                    asked = asked + id
                }, onListen = {}, onOpenApp = {}, onClose = { closed = true })
            }
        }
        fun step(what: String, block: () -> Unit) {
            step++
            say("voce", "$step. $what")
            val result = runCatching { block(); compose.waitForIdle() }
            if (result.isSuccess) { ok++; log.append("- ✓ $step. $what\n"); say("ok", "funcionou") }
            else {
                val why = result.exceptionOrNull()?.message?.lineSequence()?.firstOrNull()?.take(200)
                log.append("- ✗ $step. $what — $why\n")
                say("erro", why ?: "falhou")
            }
            runCatching { compose.onRoot().captureRoboImage("build/personas/bia-rapido-%02d.png".format(step)) }
        }
        step("Vê que está conectada ao PC") { compose.onNodeWithText("Conectado a PC-DA-BIA").assertIsDisplayed() }
        step("Escreve \"me avisa quando o download acabar\" e manda") {
            compose.onNode(hasSetTextAction()).performTextInput("me avisa quando o download acabar")
            compose.onNodeWithContentDescription("Enviar").performClick()
            compose.onNodeWithText("Pensando…").assertIsDisplayed()
        }
        step("A resposta do PC aparece no painel") {
            Link.jarvisAnswer("q1", "done", "Vou avisar na ilha e no celular quando terminar: video.mp4.")
            compose.onNodeWithText("Vou avisar na ilha e no celular quando terminar: video.mp4.").assertIsDisplayed()
        }
        step("O PC cai: o painel avisa que está conectando") {
            Link.update { it.copy(status = LinkStatus.Connecting) }
            compose.onNodeWithText("Conectando ao PC…").assertIsDisplayed()
        }
        step("Toca fora do painel para fechar") {
            compose.onRoot().performTouchInput { click(androidx.compose.ui.geometry.Offset(centerX, 30f)) }
            check(closed) { "o painel não fechou" }
        }
        log.append("\n**Resultado:** $ok de $step passos funcionaram.\n")
        File(out, "bia-rapido.md").writeText(log.toString())
        say("avaliacao", "bloco rápido: $ok de $step passos funcionaram")
        Link.update { LinkUi() }
    }
}

/** Bia on the touchpad screen: Copiar and Colar are there and tapping them doesn't break anything without a PC. */
@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h891dp-night-xxhdpi")
class PersonaBiaTouchpadTest {
    @get:Rule(order = 0) val activity = TestActivity()
    @get:Rule(order = 1) val compose = createComposeRule()

    @Test fun copyAndPaste() {
        assumeTrue("PERSONA_RUN not set", System.getenv("PERSONA_RUN") == "1")
        val out = File("build/personas").apply { mkdirs() }
        val log = StringBuilder("# Bia no touchpad\n\n")
        compose.setContent {
            CompositionLocalProvider(LocalStill provides true) {
                AppTheme { TouchpadScreen(connected = true, viaRelay = false, onClose = {}, initialMode = 0) }
            }
        }
        for (label in listOf("Copiar · Ctrl+C", "Colar · Ctrl+V", "Direito", "Teclado")) {
            val result = runCatching { compose.onNodeWithText(label).performClick(); compose.waitForIdle() }
            log.append(if (result.isSuccess) "- ✓ tocou em \"$label\"\n" else "- ✗ \"$label\": ${result.exceptionOrNull()?.message?.take(160)}\n")
        }
        compose.onRoot().captureRoboImage("build/personas/bia-touchpad.png")
        File(out, "bia-touchpad.md").writeText(log.toString())
        println(log)
    }
}
