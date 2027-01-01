package dev.beacon.launcher.app.ui.component

import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.beacon.launcher.app.ui.design.BeaconColors
import dev.beacon.launcher.app.ui.design.BeaconMetrics
import dev.beacon.launcher.app.ui.design.BeaconShapes

@Composable
internal fun BeaconTextField(
    value: String,
    onValueChange: (String) -> Unit,
    label: @Composable () -> Unit,
    modifier: Modifier = Modifier,
    enabled: Boolean = true,
    readOnly: Boolean = false,
    isError: Boolean = false,
    visualTransformation: VisualTransformation = VisualTransformation.None,
    interactionSource: MutableInteractionSource? = null,
) {
    val resolvedInteractionSource = interactionSource ?: remember { MutableInteractionSource() }
    val shape = BeaconShapes.Rounded
    val contentColor = when {
        !enabled -> BeaconColors.TextSecondary.copy(alpha = 0.64f)
        isError -> BeaconColors.CloseHover
        else -> BeaconColors.TextPrimary
    }
    val colors = OutlinedTextFieldDefaults.colors()
    val inputTextStyle = MaterialTheme.typography.bodySmall.copy(
        color = contentColor,
        fontSize = 12.sp,
        lineHeight = 16.sp,
    )
    val labelTextStyle = MaterialTheme.typography.labelSmall.copy(
        fontSize = 11.sp,
        lineHeight = 14.sp,
    )

    BasicTextField(
        value = value,
        onValueChange = onValueChange,
        modifier = modifier.height(BeaconMetrics.InputHeight),
        enabled = enabled,
        readOnly = readOnly,
        textStyle = inputTextStyle,
        cursorBrush = SolidColor(BeaconColors.Accent),
        visualTransformation = visualTransformation,
        singleLine = true,
        maxLines = 1,
        interactionSource = resolvedInteractionSource,
        decorationBox = { innerTextField ->
            OutlinedTextFieldDefaults.DecorationBox(
                value = value,
                innerTextField = innerTextField,
                enabled = enabled,
                singleLine = true,
                visualTransformation = visualTransformation,
                interactionSource = resolvedInteractionSource,
                isError = isError,
                label = {
                    CompositionLocalProvider(LocalTextStyle provides labelTextStyle) {
                        label()
                    }
                },
                colors = colors,
                contentPadding = PaddingValues(start = 12.dp, top = 4.dp, end = 12.dp, bottom = 4.dp),
            )
        },
    )
}
