package io.github.theuslpszbr15.dynamicisland

import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.horizontalScroll
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.remember
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.ui.res.painterResource
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Locale

private val SCard = Color(0xFF202020)
private val STile = Color(0xFF2C2C2B)
private val SMuted = Color(0xFFA19F9A)
private val SBlue = Color(0xFFF0EFEC)
private val SGreen = Color(0xFF4ADE80)
private val SOrange = Color(0xFFF5B544)
private val SRed = Color(0xFFF26B63)

/** Copies and offers on a worker thread (the PC asks first), then says how it went. */
private suspend fun offer(context: Context, work: () -> String): String =
    withContext(Dispatchers.IO) { try { work() } catch (e: Exception) { e.message ?: "Não deu para mandar." } }

/**
 * "Enviar": Arquivo, Foto/vídeo, Texto and Colar, like LocalSend's selection row, to the one paired PC (no list of
 * nearby devices). Everything goes through [FileSender]: the island asks before taking anything.
 */
@Composable
fun SendTab(state: LinkUi) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val ready = state.status == LinkStatus.Connected
    var textOpen by rememberSaveable { mutableStateOf(false) }
    var text by rememberSaveable { mutableStateOf("") }
    var result by rememberSaveable { mutableStateOf<String?>(null) }

    fun sendFiles(uris: List<Uri>) {
        if (uris.isEmpty()) return
        result = "Copiando…"
        scope.launch { result = offer(context) { FileSender.offerFiles(context, uris) } }
    }
    fun sendText(value: String) {
        if (value.isBlank()) { result = "Escreva ou cole um texto primeiro."; return }
        scope.launch {
            val answer = offer(context) { FileSender.offerText(context, value) }
            result = answer
            if (answer.startsWith("Pedido enviado")) text = ""
        }
    }

    val files = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { sendFiles(it) }
    val media = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(FileOffer.MAX_ITEMS)) { sendFiles(it) }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 18.dp)) {
        PcCard(state)
        Text("Seleção", color = Color.White, fontSize = 17.sp, fontWeight = FontWeight.SemiBold,
            modifier = Modifier.padding(top = 18.dp, bottom = 10.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            SendTile(R.drawable.ic_send_file, "Arquivo", ready, Modifier.weight(1f)) { files.launch(arrayOf("*/*")) }
            SendTile(R.drawable.ic_send_media, "Foto/vídeo", ready, Modifier.weight(1f)) {
                media.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo))
            }
        }
        Spacer(Modifier.height(10.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            SendTile(R.drawable.ic_send_text, "Texto", ready, Modifier.weight(1f)) { textOpen = true }
            SendTile(R.drawable.ic_send_paste, "Colar", ready, Modifier.weight(1f)) {
                val clip = context.getSystemService(ClipboardManager::class.java)?.primaryClip
                val item = clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)
                when {
                    item?.uri != null -> sendFiles(listOf(item.uri))
                    item?.text?.isNotBlank() == true -> sendText(item.text.toString())
                    else -> result = "Nada copiado para mandar."
                }
            }
        }
        Text(
            if (ready) "O PC pergunta antes de receber. Até ${FileOffer.MAX_ITEMS} de uma vez, 100 MB cada (vídeo 500 MB); " +
                "texto até 100 mil caracteres. De outros apps: Compartilhar → Mandar pro PC."
            else "Os botões funcionam quando o celular estiver ligado ao PC.",
            color = SMuted, fontSize = 13.sp, modifier = Modifier.padding(top = 12.dp),
        )
        result?.let {
            val good = it.startsWith("Pedido enviado") || it == "Copiando…"
            Text(it, color = if (good) SGreen else SOrange, fontSize = 14.sp, modifier = Modifier.padding(top = 10.dp))
        }
        if (textOpen) {
            Column(Modifier.padding(top = 18.dp).fillMaxWidth().background(SCard, RoundedCornerShape(24.dp)).padding(14.dp)) {
                Text("Texto", color = Color.White, fontWeight = FontWeight.SemiBold, fontSize = 15.sp)
                OutlinedTextField(
                    value = text, onValueChange = { if (it.length <= FileOffer.MAX_TEXT_CHARS) text = it },
                    placeholder = { Text("Escreva ou cole aqui") },
                    modifier = Modifier.fillMaxWidth().heightIn(min = 140.dp, max = 300.dp).padding(top = 8.dp),
                )
                Row(Modifier.padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text("${text.length} / ${FileOffer.MAX_TEXT_CHARS}", color = SMuted, fontSize = 12.sp, modifier = Modifier.weight(1f))
                    TextButton(onClick = { textOpen = false }) { Text("Fechar") }
                    Button(onClick = { sendText(text) }, enabled = ready && text.isNotBlank(), shape = RoundedCornerShape(12.dp)) {
                        Text("Enviar")
                    }
                }
            }
        }
        Spacer(Modifier.height(24.dp))
    }
}

@Composable
private fun PcCard(state: LinkUi) {
    val (color, line) = when (state.status) {
        LinkStatus.Connected -> SGreen to if (state.viaRelay) "Conectado pela internet" else "Conectado pela rede local"
        LinkStatus.Connecting -> SOrange to "Procurando o PC…"
        LinkStatus.Paused -> SMuted to "Parado: toque em Procurar o PC lá em cima"
        else -> SRed to (state.message ?: "Sem conexão com o PC")
    }
    Row(Modifier.padding(top = 4.dp).fillMaxWidth().background(SCard, RoundedCornerShape(24.dp)).padding(16.dp),
        verticalAlignment = Alignment.CenterVertically) {
        Icon(painterResource(R.drawable.ic_pc), contentDescription = null, tint = Color.White,
            modifier = Modifier.padding(end = 14.dp).size(30.dp))
        Column(Modifier.weight(1f)) {
            Text("Para: " + state.desktop.ifEmpty { state.pairing?.name ?: "PC" }, color = Color.White, fontSize = 16.sp,
                fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 2.dp)) {
                Box(Modifier.size(8.dp).background(color, CircleShape))
                Text(line, color = SMuted, fontSize = 13.sp, modifier = Modifier.padding(start = 6.dp))
            }
        }
    }
}

@Composable
private fun SendTile(icon: Int, label: String, enabled: Boolean, modifier: Modifier, onClick: () -> Unit) {
    Column(
        modifier.height(92.dp).background(if (enabled) STile else STile.copy(alpha = 0.4f), RoundedCornerShape(24.dp))
            .clickable(enabled = enabled, onClick = onClick).padding(10.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center,
    ) {
        Icon(painterResource(icon), contentDescription = null, tint = if (enabled) Color.White else SMuted, modifier = Modifier.size(26.dp))
        Text(label, color = if (enabled) Color.White else SMuted, fontWeight = FontWeight.SemiBold, fontSize = 14.sp,
            modifier = Modifier.padding(top = 6.dp))
    }
}

/** "Histórico": Recebidos, Enviados and Pendentes (both ways), then the received Imagens and Vídeos with a viewer. */
@Composable
fun HistoryTab(records: List<TransferRecord>, state: LinkUi) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val ready = state.status == LinkStatus.Connected
    val mine by FileSender.waiting.collectAsState()
    // 0 Recebidos, 1 Enviados, 2 Pendentes, 3 Imagens, 4 Vídeos
    var segment by rememberSaveable { mutableStateOf(0) }
    var confirmClear by rememberSaveable { mutableStateOf(false) }
    // long press selects: row keys (History.key) in Recebidos/Enviados, file uris in Imagens/Vídeos
    var selected by remember { mutableStateOf(setOf<String>()) }
    var confirmDelete by remember { mutableStateOf(false) }
    // files Android asked the person to confirm (not created by this install)
    var pendingAsk by remember { mutableStateOf(setOf<String>()) }
    val sent = segment == 1
    val shown = records.filter { it.sent == sent }
    val waiting = state.files.size + mine.size
    val media = remember(records, segment) { if (segment == 3 || segment == 4) Media.entries(records, videos = segment == 4) else emptyList() }
    val askDelete = rememberLauncherForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { result ->
        if (result.resultCode == android.app.Activity.RESULT_OK) pendingAsk.also { pendingAsk = emptySet() }.let { History.dropUris(context, it) }
        else pendingAsk = emptySet()
    }
    fun toggle(key: String) { selected = if (key in selected) selected - key else selected + key }
    fun selectedUris(): Set<String> = if (segment == 0) shown.filter { History.key(it) in selected }.flatMap { it.uris }.toSet() else selected
    fun deleteSelected() {
        val keys = if (segment == 0) selected else emptySet()
        val uris = selectedUris()
        selected = emptySet()
        scope.launch {
            val ask = withContext(Dispatchers.IO) { FileReceiver.delete(context, uris) }
            History.dropUris(context, uris - ask.map { it.toString() }.toSet())
            // texts (and rows whose files Android still has to confirm) leave the list too
            History.removeAll(context, keys)
            if (ask.isNotEmpty()) {
                pendingAsk = ask.map { it.toString() }.toSet()
                val request = android.provider.MediaStore.createDeleteRequest(context.contentResolver, ask)
                askDelete.launch(androidx.activity.result.IntentSenderRequest.Builder(request.intentSender).build())
            } else Toast.makeText(context, if (uris.size == 1) "Apagado" else "${uris.size} arquivos apagados", Toast.LENGTH_SHORT).show()
        }
    }
    Column(Modifier.fillMaxSize().padding(horizontal = 18.dp)) {
        Row(Modifier.padding(top = 4.dp, bottom = 10.dp).fillMaxWidth().background(SCard, RoundedCornerShape(14.dp))
            .horizontalScroll(rememberScrollState()).padding(4.dp), horizontalArrangement = Arrangement.spacedBy(2.dp)) {
            listOf("Recebidos", "Enviados", if (waiting > 0) "Pendentes ($waiting)" else "Pendentes", "Imagens", "Vídeos", "Copiados do PC")
                .take(if (state.pcClips != null) 6 else 5)
                .forEachIndexed { i, label ->
                    Box(
                        Modifier.height(38.dp)
                            .background(if (segment == i) SBlue.copy(alpha = 0.3f) else Color.Transparent, RoundedCornerShape(11.dp))
                            .clickable { segment = i; selected = emptySet() }.padding(horizontal = 14.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        Text(label, color = if (i == 2 && waiting > 0 && segment != i) SOrange else Color.White,
                            fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 1)
                    }
                }
        }
        if (selected.isNotEmpty() && segment != 2 && segment != 5) {
            val all = if (segment == 3 || segment == 4) media.map { it.uri } else shown.map(History::key)
            SelectionBar(selected.size, allSelected = selected.containsAll(all),
                onAll = { selected = if (selected.containsAll(all)) emptySet() else all.toSet() },
                onRemove = if (segment == 0 || segment == 1) ({ History.removeAll(context, selected); selected = emptySet() }) else null,
                onDelete = if (segment != 1) ({ confirmDelete = true }) else null,
                onCancel = { selected = emptySet() })
        }
        when (segment) {
            2 -> PendingList(state, mine, Modifier.weight(1f))
            5 -> PcClipList(state.pcClips.orEmpty(), Modifier.weight(1f))
            3, 4 -> MediaGrid(media, videos = segment == 4, modifier = Modifier.weight(1f), selected = selected, onSelect = ::toggle)
            else -> RecordList(shown, sent, ready, context, scope, Modifier.weight(1f), selected, ::toggle,
                onDelete = { record -> selected = setOf(History.key(record)); confirmDelete = true }) { confirmClear = true }
        }
    }
    if (confirmDelete) {
        val count = selectedUris().size
        androidx.compose.material3.AlertDialog(
            onDismissRequest = { confirmDelete = false },
            title = { Text(if (count == 1) "Apagar o arquivo?" else "Apagar $count arquivos?") },
            text = { Text(if (count == 0) "Só sai da lista." else "Some do celular (galeria e Downloads) e da lista. Não dá para desfazer.") },
            confirmButton = { TextButton(onClick = { confirmDelete = false; deleteSelected() }) { Text("Apagar", color = SRed) } },
            dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text("Cancelar") } },
        )
    }
    if (confirmClear) {
        androidx.compose.material3.AlertDialog(
            onDismissRequest = { confirmClear = false },
            title = { Text("Limpar a lista?") },
            text = { Text("Os arquivos continuam onde estão; só a lista some.") },
            confirmButton = { TextButton(onClick = { confirmClear = false; History.clear(context, sent) }) { Text("Limpar", color = SRed) } },
            dismissButton = { TextButton(onClick = { confirmClear = false }) { Text("Cancelar") } },
        )
    }
}

@Composable
private fun RecordList(
    shown: List<TransferRecord>,
    sent: Boolean,
    ready: Boolean,
    context: Context,
    scope: kotlinx.coroutines.CoroutineScope,
    modifier: Modifier,
    selected: Set<String>,
    onSelect: (String) -> Unit,
    onDelete: (TransferRecord) -> Unit,
    onClear: () -> Unit,
) {
    Column(modifier) {
        if (shown.isEmpty()) {
            Text(if (sent) "Nada enviado ainda. Use a aba Enviar ou Compartilhar → Mandar pro PC em qualquer app."
                else "Nada recebido ainda. No PC, solte arquivos no lado \"celular\" da ilha ou use a janela Celular.",
                color = SMuted, fontSize = 14.sp)
        }
        LazyColumn(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            items(shown, key = { "${it.sent}-${it.id}" }) { record ->
                val key = History.key(record)
                RecordRow(record, ready, selected = key in selected, selecting = selected.isNotEmpty(),
                    onSelect = { onSelect(key) },
                    onDelete = { onDelete(record) },
                    onOpen = { open(context, record) },
                    onCopy = { t ->
                        FileReceiver.copy(context, t)
                        Toast.makeText(context, "Texto copiado", Toast.LENGTH_SHORT).show()
                    },
                    onCopyPicture = { uri ->
                        FileReceiver.copyPicture(context, Uri.parse(uri))
                        Toast.makeText(context, "Imagem copiada", Toast.LENGTH_SHORT).show()
                    },
                    onSave = { save(context, record) },
                    onResend = { t ->
                        scope.launch {
                            val answer = offer(context) { FileSender.offerText(context, t) }
                            Toast.makeText(context, answer, Toast.LENGTH_LONG).show()
                        }
                    },
                    onRemove = { History.remove(context, record.id, record.sent) })
            }
            if (shown.isNotEmpty() && selected.isEmpty()) item {
                TextButton(onClick = onClear, modifier = Modifier.padding(vertical = 8.dp)) {
                    Text("Limpar a lista", color = SRed)
                }
            }
        }
    }
}

@OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
@Composable
private fun RecordRow(
    record: TransferRecord,
    ready: Boolean,
    selected: Boolean,
    selecting: Boolean,
    onSelect: () -> Unit,
    onDelete: () -> Unit,
    onOpen: () -> Unit,
    onCopy: (String) -> Unit,
    onCopyPicture: (String) -> Unit,
    onSave: () -> Unit,
    onResend: (String) -> Unit,
    onRemove: () -> Unit,
) {
    val statusColor = when (record.status) {
        "No PC", "Recebido", "Copiado", "Salvo" -> SGreen
        "Esperando o PC", "Enviando", "Pendente no PC", "Na fila", "Vai de novo quando ligar" -> SOrange
        "Recusado", "Não aceito", "Cancelado", "Expirou" -> SMuted
        else -> SRed
    }
    Column(Modifier.fillMaxWidth().background(if (selected) SBlue.copy(alpha = 0.18f) else SCard, RoundedCornerShape(16.dp))
        .combinedClickable(onClick = { if (selecting) onSelect() }, onLongClick = onSelect).padding(14.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (selecting) SelectDot(selected, Modifier.padding(end = 12.dp))
            Icon(painterResource(when {
                record.isText -> R.drawable.ic_send_text
                record.count > 1 -> R.drawable.ic_tab_tray
                else -> R.drawable.ic_send_file
            }), contentDescription = null, tint = SMuted, modifier = Modifier.padding(end = 12.dp).size(22.dp))
            Column(Modifier.weight(1f)) {
                Text(record.text?.let(::preview) ?: record.title, color = Color.White, fontWeight = FontWeight.SemiBold,
                    fontSize = 15.sp, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Row {
                    Text(record.status, color = statusColor, fontSize = 12.5.sp)
                    Text(" · ${whenText(record.at)} · " + (record.text?.let { "${it.length} caracteres" } ?: sizeText(record.bytes)),
                        color = SMuted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
        if (!selecting) Row(Modifier.padding(top = 6.dp)) {
            val text = record.text
            if (text != null) {
                TextButton(onClick = { onCopy(text) }) { Text("Copiar") }
                if (!record.sent) TextButton(onClick = onSave) { Text("Baixar") }
                if (record.sent) TextButton(onClick = { onResend(text) }, enabled = ready) { Text("Mandar de novo") }
            } else if (!record.sent && record.uris.isNotEmpty()) {
                TextButton(onClick = onOpen) { Text(if (record.uris.size > 1) "Abrir o primeiro" else "Abrir") }
                if (record.uris.size == 1 && Media.isImage(record.mimes.firstOrNull().orEmpty()))
                    TextButton(onClick = { onCopyPicture(record.uris[0]) }) { Text("Copiar") }
                if (record.uris.any { !FileReceiver.inGallery(it) }) TextButton(onClick = onSave) { Text("Baixar") }
            }
            Spacer(Modifier.weight(1f))
            if (!record.sent && record.uris.isNotEmpty()) TextButton(onClick = onDelete) { Text("Apagar", color = SRed) }
            TextButton(onClick = onRemove) { Text("Tirar", color = SMuted) }
        }
    }
}

/** The PC's clipboard history: a tap copies it here. */
@Composable
private fun PcClipList(clips: List<String>, modifier: Modifier) {
    val context = LocalContext.current
    if (clips.isEmpty()) {
        Text("Nada copiado no PC ainda. O que você copiar lá aparece aqui (com o histórico e a área de transferência ligados no PC).",
            color = SMuted, fontSize = 14.sp, modifier = modifier)
        return
    }
    LazyColumn(modifier, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        items(clips) { text ->
            Row(Modifier.fillMaxWidth().background(SCard, RoundedCornerShape(14.dp))
                .clickable {
                    FileReceiver.copy(context, text)
                    Toast.makeText(context, "Copiado", Toast.LENGTH_SHORT).show()
                }.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(preview(text), color = Color.White, fontSize = 14.5.sp, maxLines = 3, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f))
                Text("Copiar", color = SMuted, fontSize = 13.sp, modifier = Modifier.padding(start = 10.dp))
            }
        }
    }
}

/** "3 selecionados" with Tudo, Tirar da lista (only the list), Apagar (the files too) and ✕. */
@Composable
private fun SelectionBar(count: Int, allSelected: Boolean, onAll: () -> Unit, onRemove: (() -> Unit)?, onDelete: (() -> Unit)?, onCancel: () -> Unit) {
    Row(Modifier.fillMaxWidth().padding(bottom = 10.dp).background(SCard, RoundedCornerShape(14.dp)).padding(horizontal = 6.dp),
        verticalAlignment = Alignment.CenterVertically) {
        TextButton(onClick = onCancel) { Text("✕", color = Color.White) }
        Text(if (count == 1) "1 selecionado" else "$count selecionados", color = Color.White, fontWeight = FontWeight.SemiBold,
            fontSize = 14.sp, modifier = Modifier.weight(1f))
        TextButton(onClick = onAll) { Text(if (allSelected) "Nenhum" else "Tudo") }
        if (onRemove != null) TextButton(onClick = onRemove) { Text("Tirar", color = SMuted) }
        if (onDelete != null) TextButton(onClick = onDelete) { Text("Apagar", color = SRed) }
    }
}

/** The round check of a selected row or tile. */
@Composable
fun SelectDot(selected: Boolean, modifier: Modifier = Modifier) {
    Box(modifier.size(22.dp)
        .background(if (selected) Color(0xFF4F8BFF) else Color.Black.copy(alpha = 0.35f), CircleShape)
        .border(1.5.dp, Color.White.copy(alpha = if (selected) 0f else 0.8f), CircleShape),
        contentAlignment = Alignment.Center) {
        if (selected) Text("✓", color = Color.White, fontSize = 13.sp, fontWeight = FontWeight.Bold)
    }
}

/** Baixar: a text as a .txt in Downloads, a picture kept only for the clipboard into the gallery. */
private fun save(context: Context, record: TransferRecord) {
    val text = record.text
    val ok = if (text != null) FileReceiver.saveText(context, text) != null
    else record.uris.filterNot(FileReceiver::inGallery).all { uri ->
        val mime = record.mimes.getOrElse(record.uris.indexOf(uri)) { "image/png" }
        val name = Uri.parse(uri).lastPathSegment?.substringAfterLast('/') ?: record.title
        FileReceiver.saveCopy(context, Uri.parse(uri), name, mime)?.also { History.replaceUri(context, uri, it.toString()) } != null
    }
    Toast.makeText(context, when {
        !ok -> "Não deu para salvar (a cópia pode ter sido apagada)"
        text != null -> "Salvo em Downloads/${FileReceiver.FOLDER}"
        else -> "Salvo na galeria"
    }, Toast.LENGTH_SHORT).show()
}

/** Pictures and videos open in the app's viewer; anything else with whatever app handles it (only this app's own
 * MediaStore entries are listed). */
private fun open(context: Context, record: TransferRecord) {
    val media = Media.entries(listOf(record), videos = false) + Media.entries(listOf(record), videos = true)
    if (media.isNotEmpty()) return MediaViewerActivity.open(context, media, 0)
    val uri = record.uris.firstOrNull()?.let(Uri::parse) ?: return
    val intent = Intent(Intent.ACTION_VIEW).setDataAndType(uri, record.mimes.firstOrNull() ?: "*/*")
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
    try { context.startActivity(intent) }
    catch (_: Exception) { Toast.makeText(context, "Esse arquivo não existe mais ou nenhum app abre ele.", Toast.LENGTH_LONG).show() }
}

private fun preview(text: String): String {
    val line = text.split(Regex("\\s+")).filter { it.isNotEmpty() }.joinToString(" ")
    return if (line.length > 90) line.take(90) + "…" else line
}

private fun sizeText(bytes: Long) =
    if (bytes < 1024 * 1024) "${maxOf(1, bytes / 1024)} KB" else String.format(Locale.US, "%.1f MB", bytes / (1024.0 * 1024.0))

private fun whenText(at: Long): String {
    val day = Calendar.getInstance().apply { timeInMillis = at }
    val today = Calendar.getInstance()
    val hour = SimpleDateFormat("HH:mm", Locale.getDefault()).format(at)
    fun same(a: Calendar, b: Calendar) = a.get(Calendar.YEAR) == b.get(Calendar.YEAR) && a.get(Calendar.DAY_OF_YEAR) == b.get(Calendar.DAY_OF_YEAR)
    if (same(day, today)) return "hoje $hour"
    today.add(Calendar.DAY_OF_YEAR, -1)
    if (same(day, today)) return "ontem $hour"
    return SimpleDateFormat("dd/MM HH:mm", Locale.getDefault()).format(at)
}
