@file:OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)

package com.nexonic.downloadmanager.ui

import android.content.Intent
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.ExpandLess
import androidx.compose.material.icons.outlined.ExpandMore
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.Checkbox
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.nexonic.downloadmanager.convert.ConvertAction
import com.nexonic.downloadmanager.convert.ConvertInput
import com.nexonic.downloadmanager.convert.ConvertKind
import com.nexonic.downloadmanager.convert.ConvertOptions
import com.nexonic.downloadmanager.convert.ConvertQuality
import com.nexonic.downloadmanager.convert.ConvertState
import com.nexonic.downloadmanager.convert.Converter
import com.nexonic.downloadmanager.convert.ConverterJob
import com.nexonic.downloadmanager.convert.Corner
import com.nexonic.downloadmanager.convert.Media3Engine
import com.nexonic.downloadmanager.convert.MediaPart
import com.nexonic.downloadmanager.core.tr

private data class Choice(val label: String, val action: ConvertAction, val format: String)

/** The Converter: files from the phone or from downloads, what to make of them, options, and the conversions. */
@Composable
fun ConverterScreen(message: (String) -> Unit) {
    val context = LocalContext.current
    val files = remember { mutableStateListOf<ConvertInput>() }
    var choice by remember { mutableStateOf<Choice?>(null) }
    var quality by remember { mutableStateOf(ConvertQuality.BALANCED) }
    var showMore by remember { mutableStateOf(false) }
    var size by remember { mutableStateOf(0) }
    var crop by remember { mutableStateOf(listOf("", "", "", "")) }
    var rotate by remember { mutableStateOf(0) }
    var flipH by remember { mutableStateOf(false) }
    var flipV by remember { mutableStateOf(false) }
    var gray by remember { mutableStateOf(false) }
    var start by remember { mutableStateOf("") }
    var end by remember { mutableStateOf("") }
    var speed by remember { mutableStateOf(1f) }
    var fps by remember { mutableStateOf(0) }
    var fadeIn by remember { mutableStateOf("") }
    var fadeOut by remember { mutableStateOf("") }
    var every by remember { mutableStateOf("1") }
    var volume by remember { mutableStateOf(100) }
    var normalize by remember { mutableStateOf(false) }
    var mono by remember { mutableStateOf(false) }
    var mute by remember { mutableStateOf(false) }
    var targetSize by remember { mutableStateOf("") }
    var text by remember { mutableStateOf("") }
    var logo by remember { mutableStateOf<Uri?>(null) }
    var corner by remember { mutableStateOf(Corner.BOTTOM_RIGHT) }
    var subtitles by remember { mutableStateOf<Uri?>(null) }
    var pages by remember { mutableStateOf("") }
    var splitEvery by remember { mutableStateOf("") }
    var insertAfter by remember { mutableStateOf("0") }
    val parts = remember { mutableStateListOf<MediaPart>() }
    var removeParts by remember { mutableStateOf(false) }
    var splitMinutes by remember { mutableStateOf("") }
    var splitAt by remember { mutableStateOf("") }

    fun keep(uri: Uri) = runCatching { context.contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }

    val kinds = files.map { Converter.kindOf(it.name) }
    val choices: List<Choice> = remember(files.toList()) {
        if (files.isEmpty()) return@remember emptyList()
        val first = files.first().name
        val shared = files.map { f -> Converter.targets(Converter.kindOf(f.name)).map { it.format }.toSet() }.reduce { a, b -> a intersect b }
        val list = Converter.targets(Converter.kindOf(first)).filter { it.format in shared }
            .filter { it.format != "mp4-hevc" || Media3Engine.hevcSupported() }
            .map { Choice(it.label, ConvertAction.CONVERT, it.format) }.toMutableList()
        fun all(vararg k: ConvertKind) = kinds.all { it in k }
        if (all(ConvertKind.VIDEO, ConvertKind.AUDIO, ConvertKind.IMAGE, ConvertKind.PDF, ConvertKind.DOCUMENT))
            list += Choice("Make smaller (same format)", ConvertAction.COMPRESS, "")
        if (all(ConvertKind.VIDEO, ConvertKind.AUDIO)) {
            if (files.size == 1) {
                list += Choice("Cut: keep or take out parts", ConvertAction.CUT, "")
                list += Choice("Split into pieces (every few minutes or at times)", ConvertAction.SPLIT_MEDIA, "")
            }
            list += Choice("Cut part (choose From and To)", ConvertAction.TRIM, "")
            if (files.size > 1 && (all(ConvertKind.VIDEO) || all(ConvertKind.AUDIO)))
                list += if (all(ConvertKind.AUDIO)) Choice("Join into one MP3", ConvertAction.JOIN, "mp3") else Choice("Join into one MP4", ConvertAction.JOIN, "mp4")
        }
        if (all(ConvertKind.VIDEO)) list += Choice("Save pictures from the video", ConvertAction.FRAMES, "")
        if (files.size == 2 && kinds[0] == ConvertKind.VIDEO && kinds[1] in setOf(ConvertKind.AUDIO, ConvertKind.VIDEO))
            list += Choice("Replace the video's sound with the second file's", ConvertAction.ADD_SOUND, "")
        if (all(ConvertKind.IMAGE) && files.size > 1) list += Choice("Put all pictures into one PDF", ConvertAction.IMAGES_TO_PDF, "pdf")
        if (all(ConvertKind.PDF)) {
            if (files.size > 1) list += Choice("Merge into one PDF", ConvertAction.PDF_MERGE, "pdf")
            list += Choice("Split (per page, every few pages or by ranges)", ConvertAction.PDF_SPLIT, "")
            list += Choice("Keep only some pages", ConvertAction.PDF_PAGES, "pdf")
            list += Choice("Delete pages", ConvertAction.PDF_DELETE, "pdf")
            list += Choice("Save each page as a picture", ConvertAction.PDF_PAGES_AS_PICTURES, "")
        }
        if (files.size > 1 && all(ConvertKind.PDF, ConvertKind.IMAGE, ConvertKind.TEXT)) {
            if (kinds[0] == ConvertKind.PDF) list += Choice("Insert the other files into the first PDF", ConvertAction.PDF_INSERT, "pdf")
            list += Choice("Combine all into one PDF (in the list's order)", ConvertAction.COMBINE, "pdf")
            list += Choice("Combine all into one Word document (text)", ConvertAction.COMBINE, "docx")
        }
        list
    }
    if (choice !in choices) choice = choices.firstOrNull()

    fun add(list: List<ConvertInput>) { list.forEach { i -> if (files.none { it.uri == i.uri }) files += i } }

    // Files sent from a download's "Convert".
    LaunchedEffect(Converter.incoming.size) {
        if (Converter.incoming.isNotEmpty()) { add(Converter.incoming.toList()); Converter.incoming.clear() }
    }
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        uris.forEach { keep(it) }
        add(uris.map { ConvertInput(it, Converter.nameOf(context, it)) })
    }
    val pickLogo = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> uri?.let { keep(it); logo = it } }
    val pickSubtitles = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> uri?.let { keep(it); subtitles = it } }

    val media = kinds.isNotEmpty() && kinds.all { it == ConvertKind.VIDEO || it == ConvertKind.AUDIO || it == ConvertKind.IMAGE }
    val video = ConvertKind.VIDEO in kinds
    val picture = video || ConvertKind.IMAGE in kinds
    val sound = kinds.any { it == ConvertKind.VIDEO || it == ConvertKind.AUDIO }
    val toSound = (choice?.format ?: "") in Converter.soundFormats
    val editable = media && choice?.action in setOf(ConvertAction.CONVERT, ConvertAction.TRIM, ConvertAction.COMPRESS, ConvertAction.FRAMES,
        ConvertAction.CUT, ConvertAction.SPLIT_MEDIA)
    val pageTask = choice?.action in setOf(ConvertAction.PDF_PAGES, ConvertAction.PDF_DELETE, ConvertAction.PDF_SPLIT, ConvertAction.PDF_INSERT)
    val pieceTask = choice?.action == ConvertAction.CUT || choice?.action == ConvertAction.SPLIT_MEDIA
    val copyOnly = choice?.format == "mkv"

    Column(Modifier.fillMaxSize()) {
        TopAppBar(title = { Text(tr("Converter")) })
        LazyColumn(Modifier.fillMaxSize().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            item {
                Text(tr("Convert and edit videos, sounds, pictures and PDFs on this phone. The originals are kept; results go to Download/Nexonic/Converted."),
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            item {
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(12.dp)) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Text(tr("Files"), style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
                            TextButton(onClick = { pick.launch(arrayOf("*/*")) }) { Icon(Icons.Outlined.Add, null); Text(tr("Add files")) }
                            if (files.isNotEmpty()) TextButton(onClick = { files.clear() }) { Text(tr("Clear")) }
                        }
                        if (files.isEmpty()) Text(tr("Pick files here, or open a finished download and choose Convert."), style = MaterialTheme.typography.bodySmall)
                        files.toList().forEachIndexed { i, f ->
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                Text(f.name, Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                                if (files.size > 1) {
                                    // The order matters for combining and inserting.
                                    TextButton(onClick = { if (i > 0) files.add(i - 1, files.removeAt(i)) }, enabled = i > 0) { Text("↑") }
                                    TextButton(onClick = { if (i < files.size - 1) files.add(i + 1, files.removeAt(i)) }, enabled = i < files.size - 1) { Text("↓") }
                                }
                                IconButton(onClick = { files.remove(f) }) { Icon(Icons.Outlined.Close, tr("Remove")) }
                            }
                        }
                    }
                }
            }
            if (files.isNotEmpty()) item {
                var open by remember { mutableStateOf(false) }
                Text(tr("Convert to"), style = MaterialTheme.typography.titleSmall)
                Box {
                    OutlinedButton(onClick = { open = true }, Modifier.fillMaxWidth()) {
                        Text(choice?.let { tr(it.label) } ?: tr("These files can't be converted together"), Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
                        Icon(Icons.Outlined.ExpandMore, null)
                    }
                    DropdownMenu(open, { open = false }) {
                        choices.forEach { c -> DropdownMenuItem(text = { Text(tr(c.label)) }, onClick = { choice = c; open = false }) }
                    }
                }
                val hint = when {
                    choice?.action == ConvertAction.COMBINE && choice?.format == "docx" -> "The text of every file, page by page (Word, Excel and PowerPoint files need a computer)."
                    choice?.action in setOf(ConvertAction.COMBINE, ConvertAction.PDF_INSERT) -> "PDFs, pictures and text files, in the list's order (use ↑ ↓ to change it)."
                    choice?.format == "docx" -> "The text, page by page (the layout is not kept)."
                    choice?.format == "xlsx" -> "Text in rows and columns, one sheet per page."
                    choice?.format == "mp4-hevc" -> "About half the size of H.264; plays on recent phones, TVs and computers."
                    copyOnly -> "Re-packed without re-encoding: quick, and the same quality."
                    choice?.action == ConvertAction.COMPRESS && kinds.any { it == ConvertKind.PDF || it == ConvertKind.DOCUMENT } ->
                        "Only the pictures inside are made smaller: text, links and layout stay exactly as they are."
                    else -> null
                }
                hint?.let { Text(tr(it), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
            }
            if (choice?.action == ConvertAction.COMPRESS) item {
                Text(tr("How much smaller"), style = MaterialTheme.typography.titleSmall)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf(ConvertQuality.BEST to "Light (best quality)", ConvertQuality.BALANCED to "Medium", ConvertQuality.SMALL to "Strong (smallest file)").forEach { (q, label) ->
                        FilterChip(selected = quality == q, onClick = { quality = q }, label = { Text(tr(label)) })
                    }
                }
            }
            if (media && !copyOnly && choice?.action != ConvertAction.COMPRESS) item {
                Text(tr("Quality"), style = MaterialTheme.typography.titleSmall)
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    listOf(ConvertQuality.BEST to "Best", ConvertQuality.BALANCED to "Balanced", ConvertQuality.SMALL to "Smaller file").forEach { (q, label) ->
                        FilterChip(selected = quality == q, onClick = { quality = q }, label = { Text(tr(label)) })
                    }
                }
            }
            if (choice?.action == ConvertAction.CUT && files.size == 1) item {
                Section("Parts")
                CutEditor(files.first(), parts, removeParts, { removeParts = it }, message)
            }
            if (choice?.action == ConvertAction.SPLIT_MEDIA) item {
                Section("Pieces")
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    NumberField(tr("A new piece every … minutes"), splitMinutes, Modifier.weight(1f)) { splitMinutes = it }
                    OutlinedTextField(splitAt, { splitAt = it }, Modifier.weight(1f), label = { Text(tr("or at (1:30, 5:00)")) }, singleLine = true)
                }
            }
            if ((editable && !copyOnly) || choice?.action == ConvertAction.PDF_PAGES) item {
                Row(Modifier.fillMaxWidth().clickable { showMore = !showMore }.padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(tr("Edit and more options"), style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
                    Icon(if (showMore || choice?.action == ConvertAction.PDF_PAGES) Icons.Outlined.ExpandLess else Icons.Outlined.ExpandMore, null)
                }
            }
            if (showMore && editable && !copyOnly) item {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (picture && !toSound) {
                        Section("Picture")
                        Chips("Size", listOf(0 to "Original", 1920 to "1080p", 1280 to "720p", 854 to "480p", 640 to "360p"), size) { size = it }
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            listOf("Left", "Top", "Right", "Bottom").forEachIndexed { i, label ->
                                NumberField(tr(label), crop[i], Modifier.weight(1f)) { v -> crop = crop.toMutableList().also { it[i] = v } }
                            }
                        }
                        Text(tr("Pixels cut off each side"), style = MaterialTheme.typography.bodySmall)
                        Chips("Turn", listOf(0 to "None", 90 to "90°", 180 to "180°", 270 to "270°"), rotate) { rotate = it }
                        FlowRow {
                            Check("Flip left to right", flipH) { flipH = it }
                            Check("Flip upside down", flipV) { flipV = it }
                            Check("Black and white", gray) { gray = it }
                        }
                    }
                    if (sound) {
                        Section("Time")
                        if (!pieceTask) Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            NumberField(tr("From (1:30)"), start, Modifier.weight(1f), decimal = false) { start = it }
                            NumberField(tr("To"), end, Modifier.weight(1f), decimal = false) { end = it }
                        }
                        Chips("Speed", listOf(0.5f to "0.5×", 0.75f to "0.75×", 1f to "Normal", 1.25f to "1.25×", 1.5f to "1.5×", 2f to "2×", 3f to "3×"), speed) { speed = it }
                        if (video && !toSound) Chips("Frame rate", listOf(0 to "Original", 24 to "24", 30 to "30", 60 to "60"), fps) { fps = it }
                        if (toSound) Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            NumberField(tr("Fade in (s)"), fadeIn, Modifier.weight(1f)) { fadeIn = it }
                            NumberField(tr("Fade out (s)"), fadeOut, Modifier.weight(1f)) { fadeOut = it }
                        }
                        if (choice?.action == ConvertAction.FRAMES) NumberField(tr("One picture every (seconds)"), every, Modifier.fillMaxWidth()) { every = it }
                    }
                    if (sound && choice?.action != ConvertAction.FRAMES) {
                        Section("Sound and size")
                        Chips("Volume", listOf(50 to "50%", 75 to "75%", 100 to "100%", 150 to "150%", 200 to "200%"), volume) { volume = it }
                        FlowRow {
                            if (toSound) Check("Even out loudness", normalize) { normalize = it }
                            Check("Mono", mono) { mono = it }
                            if (video && !toSound) Check("Remove the sound", mute) { mute = it }
                        }
                        NumberField(tr("Make the file about … MB (e.g. 10 for Discord)"), targetSize, Modifier.fillMaxWidth()) { targetSize = it }
                    }
                    if (picture && !toSound && choice?.action != ConvertAction.FRAMES && choice?.format != "gif") {
                        Section("Add")
                        OutlinedTextField(text, { text = it }, Modifier.fillMaxWidth(), label = { Text(tr("Text on the picture")) }, singleLine = true)
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            OutlinedButton(onClick = { pickLogo.launch(arrayOf("image/*")) }) { Text(tr(if (logo == null) "Add a logo…" else "Change logo…")) }
                            if (logo != null) TextButton(onClick = { logo = null }) { Text(tr("Remove")) }
                        }
                        Chips("Where", listOf(Corner.BOTTOM_RIGHT to "Bottom right", Corner.BOTTOM_LEFT to "Bottom left", Corner.TOP_RIGHT to "Top right",
                            Corner.TOP_LEFT to "Top left", Corner.CENTER to "Center"), corner) { corner = it }
                        if (video) Row(verticalAlignment = Alignment.CenterVertically) {
                            OutlinedButton(onClick = { pickSubtitles.launch(arrayOf("*/*")) }) { Text(tr(if (subtitles == null) "Add subtitles (.srt, .vtt)…" else "Change subtitles…")) }
                            if (subtitles != null) TextButton(onClick = { subtitles = null }) { Text(tr("Remove")) }
                        }
                    }
                }
            }
            if (pageTask) item {
                when (choice?.action) {
                    ConvertAction.PDF_INSERT -> NumberField(tr("Put them in after page (0 = before the first page)"), insertAfter, Modifier.fillMaxWidth(), decimal = false) { insertAfter = it }
                    ConvertAction.PDF_SPLIT -> Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        OutlinedTextField(pages, { pages = it }, Modifier.fillMaxWidth(), label = { Text(tr("One file per range (like 1-3, 4-6, 7-; empty: one page per file)")) }, singleLine = true)
                        NumberField(tr("or every … pages a new file"), splitEvery, Modifier.fillMaxWidth(), decimal = false) { splitEvery = it }
                    }
                    ConvertAction.PDF_DELETE -> OutlinedTextField(pages, { pages = it }, Modifier.fillMaxWidth(), label = { Text(tr("Pages to delete (like 2, 5-7)")) }, singleLine = true)
                    else -> OutlinedTextField(pages, { pages = it }, Modifier.fillMaxWidth(), label = { Text(tr("Pages to keep (like 1-3, 5, 8-)")) }, singleLine = true)
                }
            }
            if (files.isNotEmpty()) item {
                Button(enabled = choice != null, onClick = {
                    val c = choice ?: return@Button
                    if (c.action == ConvertAction.TRIM && Converter.timeMs(start) == null && Converter.timeMs(end) == null) {
                        message("Type where the part starts (From) or ends (To), like 1:30."); return@Button
                    }
                    if (c.action == ConvertAction.PDF_PAGES && pages.isBlank()) { message("Type which pages to keep, like 1-3, 5."); return@Button }
                    if (c.action == ConvertAction.PDF_DELETE && pages.isBlank()) { message("Type which pages to delete, like 2, 5-7."); return@Button }
                    if (c.action == ConvertAction.CUT && parts.isEmpty()) { message("Add at least one part: set its start and end, then Add part."); return@Button }
                    if (c.action == ConvertAction.SPLIT_MEDIA) {
                        val times = runCatching { Converter.parseTimes(splitAt) }.getOrElse { message(it.message ?: "Check the times"); return@Button }
                        if (times.isEmpty() && (splitMinutes.trim().replace(',', '.').toDoubleOrNull() ?: 0.0) <= 0.0) {
                            message("Type how many minutes each piece is, or the times to split at."); return@Button
                        }
                    }
                    fun num(s: String) = s.trim().replace(',', '.').toDoubleOrNull()
                    val editing = editable && !copyOnly
                    val o = ConvertOptions(
                        format = c.format, quality = quality, pages = pages,
                        maxWidth = size.takeIf { editing && picture && it > 0 },
                        cropLeft = if (editing) crop[0].toIntOrNull() ?: 0 else 0, cropTop = if (editing) crop[1].toIntOrNull() ?: 0 else 0,
                        cropRight = if (editing) crop[2].toIntOrNull() ?: 0 else 0, cropBottom = if (editing) crop[3].toIntOrNull() ?: 0 else 0,
                        rotate = if (editing) rotate else 0, flipHorizontal = editing && flipH, flipVertical = editing && flipV, grayscale = editing && gray,
                        startMs = if (editing && !pieceTask) Converter.timeMs(start) else null, endMs = if (editing && !pieceTask) Converter.timeMs(end) else null,
                        speed = if (editing) speed else 1f, frameRate = fps.takeIf { editing && it > 0 },
                        fadeIn = if (editing) num(fadeIn) ?: 0.0 else 0.0, fadeOut = if (editing) num(fadeOut) ?: 0.0 else 0.0,
                        volume = if (editing) volume else 100, normalize = editing && normalize, mono = editing && mono, mute = editing && mute,
                        targetSizeMB = if (editing) num(targetSize)?.takeIf { it > 0 } else null,
                        watermarkText = text.takeIf { editing && it.isNotBlank() }, watermarkImage = logo.takeIf { editing }, corner = corner,
                        subtitles = subtitles.takeIf { editing && video }, frameEvery = num(every)?.coerceAtLeast(0.04) ?: 1.0,
                        splitEvery = if (c.action == ConvertAction.PDF_SPLIT) splitEvery.trim().toIntOrNull()?.coerceAtLeast(0) ?: 0 else 0,
                        insertAfter = insertAfter.trim().toIntOrNull()?.coerceAtLeast(0) ?: 0,
                        parts = if (c.action == ConvertAction.CUT) parts.toList() else emptyList(), removeParts = removeParts,
                        splitMinutes = num(splitMinutes) ?: 0.0, splitAt = splitAt,
                    )
                    if (c.action in setOf(ConvertAction.JOIN, ConvertAction.PDF_MERGE, ConvertAction.IMAGES_TO_PDF, ConvertAction.ADD_SOUND,
                            ConvertAction.PDF_INSERT, ConvertAction.COMBINE))
                        Converter.add(context, files.toList(), c.action, o)
                    else files.forEach { Converter.add(context, listOf(it), c.action, o) }
                    files.clear()
                    parts.clear()
                    message("Converting… results go to Download/Nexonic/Converted")
                }, modifier = Modifier.fillMaxWidth()) { Text(tr("Convert")) }
            }
            item {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(tr("Conversions"), style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
                    if (Converter.jobs.any { it.state == ConvertState.DONE || it.state == ConvertState.FAILED || it.state == ConvertState.CANCELLED })
                        TextButton(onClick = { Converter.clearFinished() }) { Text(tr("Clear finished")) }
                }
                if (Converter.jobs.isEmpty()) Text(tr("Nothing converted yet."), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            items(Converter.jobs.toList(), key = { it.id }) { job -> JobCard(job, message) }
            item { Spacer(Modifier.height(24.dp)) }
        }
    }
}

@Composable
private fun JobCard(job: ConverterJob, message: (String) -> Unit) {
    val context = LocalContext.current
    Card(Modifier.fillMaxWidth()) {
        Column(Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(job.title, Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)
                Text(tr(job.task), style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            when (job.state) {
                ConvertState.QUEUED -> Text(tr("Waiting"), style = MaterialTheme.typography.bodySmall)
                ConvertState.CONVERTING -> LinearProgressIndicator(progress = { job.progress }, modifier = Modifier.fillMaxWidth())
                ConvertState.DONE -> Text(job.outputPath ?: tr("Done"), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.primary)
                ConvertState.FAILED -> Text(job.error ?: tr("Failed"), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
                ConvertState.CANCELLED -> Text(tr("Cancelled"), style = MaterialTheme.typography.bodySmall)
            }
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                if (job.state == ConvertState.QUEUED || job.state == ConvertState.CONVERTING) TextButton(onClick = { Converter.cancel(job) }) { Text(tr("Cancel")) }
                job.output?.takeIf { job.state == ConvertState.DONE }?.let { uri ->
                    val type = Converter.mime(job.outputPath ?: "")
                    TextButton(onClick = {
                        val i = Intent(Intent.ACTION_VIEW).setDataAndType(uri, type).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                        runCatching { context.startActivity(Intent.createChooser(i, tr("Open with"))) }.onFailure { message("No app can open this file") }
                    }) { Text(tr("Open")) }
                    TextButton(onClick = {
                        val i = Intent(Intent.ACTION_SEND).setType(type).putExtra(Intent.EXTRA_STREAM, uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                        runCatching { context.startActivity(Intent.createChooser(i, tr("Share"))) }
                    }) { Text(tr("Share")) }
                }
            }
        }
    }
}

@Composable
private fun Section(title: String) = Text(tr(title), style = MaterialTheme.typography.titleSmall, modifier = Modifier.padding(top = 6.dp))

@Composable
private fun <T> Chips(title: String, options: List<Pair<T, String>>, selected: T, onPick: (T) -> Unit) {
    Column {
        Text(tr(title), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            options.forEach { (value, label) -> FilterChip(selected = selected == value, onClick = { onPick(value) }, label = { Text(tr(label)) }) }
        }
    }
}

@Composable
private fun Check(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(end = 8.dp)) {
        Checkbox(checked, onChange)
        Text(tr(label), Modifier.clickable { onChange(!checked) })
    }
}

@Composable
private fun NumberField(label: String, value: String, modifier: Modifier, decimal: Boolean = true, onChange: (String) -> Unit) {
    OutlinedTextField(value, onChange, modifier, label = { Text(label) }, singleLine = true,
        keyboardOptions = KeyboardOptions(keyboardType = if (decimal) KeyboardType.Decimal else KeyboardType.Text))
}
