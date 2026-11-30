package io.github.theuslpszbr15.dynamicisland

import android.appwidget.AppWidgetManager
import android.content.Context
import android.content.Intent
import android.service.quicksettings.TileService
import android.widget.FrameLayout
import android.widget.RemoteViews
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.click
import androidx.compose.ui.test.hasSetTextAction
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.onRoot
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performTextInput
import androidx.compose.ui.test.performTouchInput
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

/** "Jarvis do PC" without opening the app: the panel, the quick settings tile and the home screen widget. */
@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], qualifiers = "w411dp-h891dp-night-xxhdpi")
class JarvisQuickTest {
    @get:Rule(order = 0) val activity = TestActivity()
    @get:Rule(order = 1) val compose = createComposeRule()

    private val connected = LinkUi(
        status = LinkStatus.Connected, desktop = "PC-DA-BIA",
        jarvis = listOf(
            JarvisTurn("1", "que horas é a daily?", "A Daily é às 9h30.", "done"),
            JarvisTurn("2", "pergunta feita no app", "resposta do app", "done"),
            JarvisTurn("3", "acha o pdf da prova", "", "thinking"),
        ),
    )

    @Test fun showsOnlyItsOwnQuestionsAndSends() {
        val asked = mutableListOf<String>()
        var listened = false
        var closed = false
        compose.setContent {
            AppTheme { JarvisQuickPanel(connected, paired = true, asked = listOf("1", "3"), onAsk = { asked += it }, onListen = { listened = true },
                onOpenApp = {}, onClose = { closed = true }) }
        }
        compose.onNodeWithText("Conectado a PC-DA-BIA").assertIsDisplayed()
        compose.onNodeWithText("A Daily é às 9h30.").assertIsDisplayed()
        compose.onNodeWithText("Pensando…").assertIsDisplayed()
        assertTrue(compose.onAllNodesWithText("resposta do app").fetchSemanticsNodes().isEmpty())

        compose.onNodeWithContentDescription("Falar").performClick()
        assertTrue(listened)
        compose.onNode(hasSetTextAction()).performTextInput("me avisa quando o download acabar")
        compose.onNodeWithContentDescription("Enviar").performClick()
        assertEquals(listOf("me avisa quando o download acabar"), asked)
        compose.onNodeWithContentDescription("Falar").assertIsDisplayed() // the box is empty again

        compose.onNodeWithText("Jarvis do PC").performClick()
        assertFalse("a tap on the panel closed it", closed)
        compose.onRoot().performTouchInput { click(Offset(centerX, 30f)) }
        assertTrue("a tap outside didn't close it", closed)
    }

    @Test fun notPairedOrConnectingSaySo() {
        var paired by mutableStateOf(false)
        compose.setContent {
            AppTheme { JarvisQuickPanel(LinkUi(status = LinkStatus.Connecting), paired = paired, asked = emptyList(), onAsk = {}, onListen = {},
                onOpenApp = {}, onClose = {}) }
        }
        compose.onNodeWithText("Celular ainda não pareado com um PC").assertIsDisplayed()
        assertTrue(compose.onAllNodesWithText("Pergunte ou peça algo").fetchSemanticsNodes().isEmpty())
        paired = true
        compose.onNodeWithText("Conectando ao PC…").assertIsDisplayed()
        compose.onNodeWithContentDescription("Falar").assertIsDisplayed()
    }

    @Test fun tileAndWidgetAreThere() {
        val app = ApplicationProvider.getApplicationContext<Context>()
        val tiles = app.packageManager.queryIntentServices(Intent(TileService.ACTION_QS_TILE).setPackage(app.packageName), 0)
        assertTrue(tiles.any { it.serviceInfo.name.endsWith(".JarvisTileService") })
        val widgets = app.packageManager.queryBroadcastReceivers(Intent(AppWidgetManager.ACTION_APPWIDGET_UPDATE).setPackage(app.packageName), 0)
        assertTrue(widgets.any { it.activityInfo.name.endsWith(".JarvisWidget") })
        // the launcher draws the layout and a tap opens the panel, listening
        RemoteViews(app.packageName, R.layout.widget_jarvis).apply(app, FrameLayout(app))
        val widgets2 = org.robolectric.Shadows.shadowOf(AppWidgetManager.getInstance(app))
        val id = widgets2.createWidget(JarvisWidget::class.java, R.layout.widget_jarvis)
        widgets2.getViewFor(id).findViewById<android.view.View>(R.id.widget_jarvis).performClick()
        val started = org.robolectric.Shadows.shadowOf(app as android.app.Application).nextStartedActivity
        assertEquals(JarvisQuickActivity::class.java.name, started?.component?.className)
        assertTrue(started!!.getBooleanExtra(JarvisQuickActivity.EXTRA_VOICE, false))
    }

    @Test fun panelOpensWithoutAPairing() {
        val controller = Robolectric.buildActivity(JarvisQuickActivity::class.java,
            Intent(ApplicationProvider.getApplicationContext(), JarvisQuickActivity::class.java)).setup()
        assertFalse(controller.get().isFinishing)
        controller.pause().stop().destroy()
    }
}
