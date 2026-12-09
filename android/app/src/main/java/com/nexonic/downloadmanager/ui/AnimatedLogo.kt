package com.nexonic.downloadmanager.ui

import android.provider.Settings
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.nexonic.downloadmanager.R
import kotlinx.coroutines.launch
import kotlin.math.sin

/**
 * The logo in About: it pops in, floats, breathes a soft glow, catches a light sweep every few seconds, leans while
 * you drag over it and spins with a ripple when tapped. Still when the phone's animations are turned off.
 */
@Composable
fun AnimatedLogo(modifier: Modifier = Modifier) {
    val context = LocalContext.current
    val still = remember {
        runCatching { Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f }
            .getOrDefault(false)
    }
    val scope = rememberCoroutineScope()
    var time by remember { mutableFloatStateOf(0f) }
    val appear = remember { Animatable(if (still) 1f else 0.6f) }
    val spin = remember { Animatable(0f) }
    val ripple = remember { Animatable(1f) }
    val tiltX = remember { Animatable(0f) }
    val tiltY = remember { Animatable(0f) }
    var pressed by remember { mutableStateOf(false) }
    val press by animateFloatAsState(if (pressed) 1f else 0f, spring(dampingRatio = 0.5f, stiffness = Spring.StiffnessMedium), label = "press")

    LaunchedEffect(still) {
        if (still) return@LaunchedEffect
        launch { appear.animateTo(1f, spring(dampingRatio = 0.55f, stiffness = Spring.StiffnessLow)) }
        val start = withFrameNanos { it }
        while (true) withFrameNanos { time = (it - start) / 1_000_000_000f }
    }

    Box(
        modifier
            .size(132.dp)
            .semantics { contentDescription = "Nexonic Download Manager" }
            .pointerInput(still) {
                if (still) return@pointerInput
                detectTapGestures(
                    onPress = {
                        pressed = true
                        tryAwaitRelease()
                        pressed = false
                    },
                    onTap = {
                        scope.launch { spin.animateTo(spin.value + 360f, spring(dampingRatio = 0.75f, stiffness = Spring.StiffnessVeryLow)) }
                        scope.launch {
                            ripple.snapTo(0f)
                            ripple.animateTo(1f, tween(900, easing = FastOutSlowInEasing))
                        }
                    },
                )
            }
            .pointerInput(still) {
                if (still) return@pointerInput
                detectDragGestures(
                    onDragEnd = {
                        scope.launch { tiltX.animateTo(0f, spring(dampingRatio = 0.6f)) }
                        scope.launch { tiltY.animateTo(0f, spring(dampingRatio = 0.6f)) }
                    },
                    onDragCancel = {
                        scope.launch { tiltX.animateTo(0f) }
                        scope.launch { tiltY.animateTo(0f) }
                    },
                ) { change, _ ->
                    val x = (change.position.x / size.width - 0.5f).coerceIn(-0.5f, 0.5f)
                    val y = (change.position.y / size.height - 0.5f).coerceIn(-0.5f, 0.5f)
                    scope.launch { tiltX.snapTo(x) }
                    scope.launch { tiltY.snapTo(y) }
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        // Soft glow in the logo's colours, breathing slowly.
        Box(
            Modifier
                .matchParentSize()
                .graphicsLayer {
                    val s = 1f + 0.06f * sin(time * 1.1f) + 0.08f * press
                    scaleX = s; scaleY = s
                }
                .background(
                    Brush.radialGradient(listOf(Color(0x7359_73FF), Color(0x26BF_4DFF), Color.Transparent)),
                    CircleShape,
                ),
        )
        // The ripple after a tap.
        Box(
            Modifier
                .size(96.dp)
                .graphicsLayer {
                    val s = 0.9f + 0.55f * ripple.value
                    scaleX = s; scaleY = s
                    alpha = 0.9f * (1f - ripple.value)
                }
                .border(3.dp, Brush.linearGradient(listOf(Color(0xFF3B82F6), Color(0xFFA855F7))), CircleShape),
        )
        val logoShape = RoundedCornerShape(22.dp)
        Box(
            Modifier
                .size(96.dp)
                .graphicsLayer {
                    val s = appear.value * (1f - 0.08f * press)
                    scaleX = s; scaleY = s
                    alpha = ((appear.value - 0.6f) / 0.4f * 1.4f).coerceIn(0f, 1f)
                    translationY = sin(time * 1.6f) * 4f * density
                    rotationY = spin.value + tiltX.value * 32f
                    rotationX = -tiltY.value * 32f
                    cameraDistance = 12f * density
                    shadowElevation = 8f * density
                    shape = logoShape
                    clip = true
                }
                .background(Color.White)
                .drawWithContent {
                    drawContent()
                    if (still) return@drawWithContent
                    // A light passes over the logo every few seconds.
                    val sweep = (time % 4.5f) / 4.5f * 2.4f - 1.2f
                    val x = sweep * size.width + size.width / 2
                    drawRect(
                        Brush.linearGradient(
                            listOf(Color.Transparent, Color.White.copy(alpha = 0.35f), Color.Transparent),
                            start = Offset(x - size.width * 0.2f, 0f),
                            end = Offset(x + size.width * 0.2f, size.height * 0.25f),
                        ),
                    )
                },
            contentAlignment = Alignment.Center,
        ) {
            // The launcher icon's foreground keeps its 18 dp safe margin on each side of a 108 dp canvas.
            Image(painterResource(R.drawable.ic_launcher_foreground), contentDescription = null, modifier = Modifier.requiredSize(144.dp))
        }
    }
}
