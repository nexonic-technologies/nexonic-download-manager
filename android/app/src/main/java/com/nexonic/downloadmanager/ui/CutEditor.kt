package com.nexonic.downloadmanager.ui

import android.graphics.Bitmap
import android.media.MediaMetadataRetriever
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.SnapshotStateList
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.nexonic.downloadmanager.convert.ConvertInput
import com.nexonic.downloadmanager.convert.ConvertKind
import com.nexonic.downloadmanager.convert.Converter
import com.nexonic.downloadmanager.convert.MediaPart
import com.nexonic.downloadmanager.core.tr
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import java.util.Locale

/** "1:05.3" or "1:02:03.5" for milliseconds. */
fun clockText(ms: Long): String {
    val tenths = (maxOf(0L, ms) + 50) / 100
    val h = tenths / 36000; val m = tenths / 600 % 60; val s = tenths / 10 % 60; val t = tenths % 10
    return if (h > 0) String.format(Locale.ROOT, "%d:%02d:%02d.%d", h, m, s, t) else String.format(Locale.ROOT, "%d:%02d.%d", m, s, t)
}

/**
 * The Converter's Cut: a picture of the video where the slider is (sounds: the slider and the times), Set start and
 * Set end, and the list of parts to keep or take out.
 */
@Composable
fun CutEditor(input: ConvertInput, parts: SnapshotStateList<com.nexonic.downloadmanager.convert.MediaPart>, remove: Boolean,
              onRemove: (Boolean) -> Unit, message: (String) -> Unit) {
    val context = LocalContext.current
    val video = Converter.kindOf(input.name) == ConvertKind.VIDEO
    val retriever = remember(input.uri) { MediaMetadataRetriever() }
    DisposableEffect(retriever) { onDispose { runCatching { retriever.release() } } }
    var length by remember(input.uri) { mutableLongStateOf(0L) }
    var at by remember(input.uri) { mutableFloatStateOf(0f) }
    var frame by remember(input.uri) { mutableStateOf<Bitmap?>(null) }
    var from by remember(input.uri) { mutableStateOf("") }
    var to by remember(input.uri) { mutableStateOf("") }

    LaunchedEffect(input.uri) {
        parts.clear()
        length = withContext(Dispatchers.IO) {
            runCatching {
                retriever.setDataSource(context, input.uri)
                retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
            }.getOrDefault(0L)
        }
    }
    LaunchedEffect(input.uri, at, length) {
        if (!video || length <= 0) return@LaunchedEffect
        delay(150)  // while the slider moves, only the picture where it stops
        frame = withContext(Dispatchers.IO) {
            runCatching {
                retriever.getFrameAtTime(at.toLong() * 1000, MediaMetadataRetriever.OPTION_CLOSEST_SYNC)?.let { b ->
                    val scale = minOf(1f, 640f / maxOf(1, b.width))
                    if (scale < 1f) Bitmap.createScaledBitmap(b, (b.width * scale).toInt().coerceAtLeast(1), (b.height * scale).toInt().coerceAtLeast(1), true) else b
                }
            }.getOrNull()
        } ?: frame
    }
    val here = at.toLong() / 100 * 100

    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        if (video) Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f).background(Color.Black), contentAlignment = Alignment.Center) {
            frame?.let { Image(it.asImageBitmap(), null, Modifier.fillMaxWidth(), contentScale = ContentScale.Fit) }
                ?: Text(tr(if (length > 0) "Loading…" else "No picture here"), color = Color.LightGray)
        }
        Slider(value = at, onValueChange = { at = it }, valueRange = 0f..maxOf(1f, length.toFloat()), enabled = length > 0)
        Text("${clockText(here)} / ${clockText(length)}", style = MaterialTheme.typography.bodySmall)
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            OutlinedButton(onClick = { at = (at - 1000f).coerceAtLeast(0f) }) { Text("−1 s") }
            OutlinedButton(onClick = { at = (at + 1000f).coerceAtMost(length.toFloat()) }) { Text("+1 s") }
            OutlinedButton(onClick = { from = clockText(here) }) { Text(tr("Set start")) }
            OutlinedButton(onClick = { to = clockText(here) }) { Text(tr("Set end")) }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
            OutlinedTextField(from, { from = it }, Modifier.weight(1f), label = { Text(tr("From")) }, singleLine = true)
            OutlinedTextField(to, { to = it }, Modifier.weight(1f), label = { Text(tr("To")) }, singleLine = true)
            OutlinedButton(onClick = {
                val start = Converter.timeMs(from) ?: 0L
                val end = Converter.timeMs(to) ?: length.takeIf { it > 0 }
                if (end == null || end <= start) message(tr("Set where the part starts and ends (the end after the start)."))
                else { parts += MediaPart(start, end); from = ""; to = "" }
            }) { Text(tr("Add part")) }
        }
        parts.toList().forEachIndexed { i, p ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("${clockText(p.startMs)} – ${clockText(p.endMs)}   (${clockText(p.endMs - p.startMs)})", Modifier.weight(1f))
                IconButton(onClick = { parts.removeAt(i) }) { Icon(Icons.Outlined.Close, tr("Remove part")) }
            }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(selected = !remove, onClick = { onRemove(false) }, label = { Text(tr("Keep only these parts")) })
            FilterChip(selected = remove, onClick = { onRemove(true) }, label = { Text(tr("Take these parts out")) })
        }
        Text(tr("Keep: only the parts in the list are saved, joined in time order. Take out: the parts are removed and the rest is joined."),
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}
