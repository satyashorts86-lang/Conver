package com.conver.app

import android.content.Context
import android.graphics.Typeface
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.content.ContextCompat
import com.google.android.material.button.MaterialButton
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.materialswitch.MaterialSwitch
import com.google.android.material.slider.Slider

/** Small factory for consistent views built in code. */
class Ui(val c: Context) {
    fun dp(v: Int) = (v * c.resources.displayMetrics.density).toInt()
    fun col(id: Int) = ContextCompat.getColor(c, id)
    fun lp(w: Int = ViewGroup.LayoutParams.MATCH_PARENT, h: Int = ViewGroup.LayoutParams.WRAP_CONTENT, top: Int = 0, bottom: Int = 0) =
        LinearLayout.LayoutParams(w, h).apply { topMargin = dp(top); bottomMargin = dp(bottom) }

    fun vbox(pad: Int = 0) = LinearLayout(c).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(pad), dp(pad), dp(pad), dp(pad)) }
    fun hbox() = LinearLayout(c).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
    fun text(t: String, size: Float = 14f, color: Int = R.color.text, bold: Boolean = false) = TextView(c).apply {
        text = t; textSize = size; setTextColor(col(color)); if (bold) typeface = Typeface.DEFAULT_BOLD
    }
    fun section(t: String) = text(t, 15f, bold = true).apply { setPadding(0, 0, 0, dp(6)) }
    fun note(t: String) = text(t, 12f, R.color.muted).apply { setPadding(0, dp(4), 0, 0) }
    fun card(vararg views: View?): LinearLayout = vbox(14).apply {
        background = ContextCompat.getDrawable(c, R.drawable.bg_card); layoutParams = lp(bottom = 10)
        views.filterNotNull().forEach { addView(it) }
    }
    fun button(t: String, accent: Boolean = false, click: () -> Unit) = MaterialButton(c).apply {
        text = t; isAllCaps = false; textSize = 14f; cornerRadius = dp(12); maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.END; setPadding(dp(10), paddingTop, dp(10), paddingBottom); setOnClickListener { click() }
        if (accent) { background = ContextCompat.getDrawable(c, R.drawable.bg_grad); backgroundTintList = null; setTextColor(0xFFFFFFFF.toInt()) }
        else { backgroundTintList = android.content.res.ColorStateList.valueOf(col(R.color.surface2)); setTextColor(col(R.color.text)) }
    }
    /** row of buttons that share the width equally */
    fun buttons(vararg b: android.view.View?) = hbox().apply {
        setPadding(0, dp(6), 0, 0)
        b.filterNotNull().forEachIndexed { i, v -> addView(v, LinearLayout.LayoutParams(0, dp(48), 1f).apply { if (i > 0) marginStart = dp(6) }) }
    }
    /** "Label ........ Value ›" row that opens a picker */
    fun row(label: String, value: String, click: () -> Unit) = hbox().apply {
        background = ContextCompat.getDrawable(c, R.drawable.bg_row); setPadding(dp(12), dp(11), dp(8), dp(11)); layoutParams = lp(bottom = 6)
        addView(text(label, 14f).apply { maxLines = 1; setPadding(0, 0, dp(10), 0) })
        addView(text(value, 13.5f, R.color.cyan).apply { gravity = Gravity.END; maxLines = 2; ellipsize = android.text.TextUtils.TruncateAt.END; layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f) })
        addView(ImageView(c).apply { setImageResource(R.drawable.ic_chevron); setColorFilter(col(R.color.muted)); layoutParams = LinearLayout.LayoutParams(dp(20), dp(20)) })
        setOnClickListener { click() }
    }
    fun switch(label: String, value: Boolean, change: (Boolean) -> Unit) = MaterialSwitch(c).apply {
        text = label; isChecked = value; textSize = 14f; setTextColor(col(R.color.text)); layoutParams = lp(bottom = 4); setOnCheckedChangeListener { _, b -> change(b) }
    }

    fun dialog() = MaterialAlertDialogBuilder(c)
    fun choose(title: String, items: List<String>, selected: Int, pick: (Int) -> Unit) {
        dialog().setTitle(title).setSingleChoiceItems(items.toTypedArray(), selected) { d, i -> d.dismiss(); pick(i) }.setNegativeButton("Отмена", null).show()
    }
    fun input(title: String, value: String, numeric: Boolean = true, hint: String? = null, done: (String) -> Unit) {
        val e = EditText(c).apply { setText(value); setSelection(value.length); this.hint = hint; inputType = if (numeric) InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL else InputType.TYPE_CLASS_TEXT }
        val box = vbox(20).apply { addView(e) }
        dialog().setTitle(title).setView(box).setPositiveButton("OK") { _, _ -> done(e.text.toString()) }.setNegativeButton("Отмена", null).show()
    }
    fun slider(title: String, from: Float, to: Float, value: Float, step: Float, fmt: (Float) -> String, done: (Float) -> Unit) {
        val label = text(fmt(value), 16f, R.color.cyan, true).apply { gravity = Gravity.CENTER }
        val s = Slider(c).apply { valueFrom = from; valueTo = to; stepSize = step; this.value = value.coerceIn(from, to); addOnChangeListener { _, v, _ -> label.text = fmt(v) } }
        dialog().setTitle(title).setView(vbox(20).apply { addView(label); addView(s) }).setPositiveButton("OK") { _, _ -> done(s.value) }.setNegativeButton("Отмена", null).show()
    }
}
