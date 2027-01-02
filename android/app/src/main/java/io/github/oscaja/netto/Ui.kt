// Piezas de la interfaz, con las vistas incluidas en Android: así Netto no necesita bibliotecas para dibujar.
package io.github.oscaja.netto

import android.app.Activity
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.BaseAdapter
import android.widget.CheckBox
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView

const val FILL = ViewGroup.LayoutParams.MATCH_PARENT
const val WRAP = ViewGroup.LayoutParams.WRAP_CONTENT

/** Una línea de una lista larga. item es lo que representa. */
class Line(val item: Any, val title: String, val detail: String, val end: String = "", val checkable: Boolean = true, val header: Boolean = false, val picture: Picture? = null)

class Ui(val a: Activity) {
    fun dp(n: Int) = (n * a.resources.displayMetrics.density + 0.5f).toInt()
    fun color(id: Int) = a.getColor(id)

    fun text(s: CharSequence, size: Float = 15f, color: Int = R.color.ink, bold: Boolean = false) = TextView(a).apply {
        text = s; textSize = size; setTextColor(color(color)); if (bold) typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    }

    fun hint(s: CharSequence) = text(s, 14f, R.color.soft)

    fun shape(fill: Int, radius: Int, stroke: Int? = null) = GradientDrawable().apply {
        setColor(color(fill)); cornerRadius = dp(radius).toFloat(); if (stroke != null) setStroke(dp(1), color(stroke))
    }

    fun touchable(base: GradientDrawable, radius: Int) = RippleDrawable(ColorStateList.valueOf(color(R.color.ripple)), base, shape(R.color.card, radius))

    fun column(vararg views: View, gap: Int = 0) = LinearLayout(a).apply {
        orientation = LinearLayout.VERTICAL
        views.forEachIndexed { i, v -> addView(v, LinearLayout.LayoutParams(FILL, WRAP).apply { if (i > 0) topMargin = dp(gap) }) }
    }

    /** La primera vista ocupa el espacio que sobra. */
    fun row(main: View, vararg rest: View) = LinearLayout(a).apply {
        gravity = Gravity.CENTER_VERTICAL
        addView(main, LinearLayout.LayoutParams(0, WRAP, 1f))
        rest.forEach { addView(it, LinearLayout.LayoutParams(WRAP, WRAP).apply { marginStart = dp(12) }) }
    }

    fun card(content: View, click: (() -> Unit)? = null) = LinearLayout(a).apply {
        val base = shape(R.color.card, 14, R.color.line)
        background = if (click == null) base else touchable(base, 14)
        setPadding(dp(16), dp(14), dp(16), dp(14))
        addView(content, LinearLayout.LayoutParams(FILL, WRAP))
        if (click != null) { isFocusable = true; setOnClickListener { click() } }
    }

    fun button(label: String, primary: Boolean = false, click: () -> Unit) = text(label, 15f, if (primary) R.color.onPrimary else R.color.primary, true).apply {
        gravity = Gravity.CENTER
        minHeight = dp(48)
        setPadding(dp(18), dp(10), dp(18), dp(10))
        background = touchable(if (primary) shape(R.color.primary, 10) else shape(R.color.card, 10, R.color.line), 10)
        isFocusable = true
        accessibilityDelegate = object : View.AccessibilityDelegate() {
            override fun onInitializeAccessibilityNodeInfo(host: View, info: android.view.accessibility.AccessibilityNodeInfo) {
                super.onInitializeAccessibilityNodeInfo(host, info); info.className = "android.widget.Button"
            }
        }
        setOnClickListener { click() }
    }

    fun enable(v: View, on: Boolean) { v.isEnabled = on; v.alpha = if (on) 1f else 0.45f }

    fun icon(id: Int, fill: Int, tint: Int) = ImageView(a).apply {
        setImageResource(id); setColorFilter(color(tint)); background = shape(fill, 12)
        setPadding(dp(11), dp(11), dp(11), dp(11)); layoutParams = LinearLayout.LayoutParams(dp(46), dp(46))
    }

    fun iconRow(icon: ImageView, content: View) = LinearLayout(a).apply {
        addView(icon)
        addView(content, LinearLayout.LayoutParams(0, WRAP, 1f).apply { marginStart = dp(14) })
    }

    /** La flecha de lo que se puede abrir. */
    fun next() = ImageView(a).apply { setImageResource(R.drawable.ic_next); setColorFilter(color(R.color.soft)); layoutParams = LinearLayout.LayoutParams(dp(18), dp(18)) }

    /** Línea que se puede tocar, para poner varias dentro de una tarjeta. */
    fun link(name: String, value: String, color: Int, click: () -> Unit, mark: Int? = null) = LinearLayout(a).apply {
        gravity = Gravity.CENTER_VERTICAL; minimumHeight = dp(48); background = touchable(shape(R.color.card, 8), 8); isFocusable = true
        if (mark != null) addView(View(a).apply { background = shape(mark, 4) }, LinearLayout.LayoutParams(dp(12), dp(12)).apply { marginEnd = dp(10) })
        addView(text(name, 15f), LinearLayout.LayoutParams(0, WRAP, 1f))
        addView(text(value, 15f, color, true).apply { gravity = Gravity.END; maxWidth = dp(190) })
        addView(next(), LinearLayout.LayoutParams(dp(18), dp(18)).apply { marginStart = dp(8) })
        setOnClickListener { click() }
    }

    /** Tarjeta de una herramienta: icono, nombre y para qué sirve. */
    fun tool(icon: Int, fill: Int, tint: Int, name: String, detail: String, click: () -> Unit) =
        card(iconRow(icon(icon, fill, tint), row(column(text(name, 16f, bold = true), hint(detail), gap = 2), next())).apply { gravity = Gravity.CENTER_VERTICAL }, click)

    fun info(i: Info, click: (() -> Unit)?): View {
        val value = text(i.value, 15f, if (i.warning) R.color.warn else R.color.ink, true).apply { gravity = Gravity.END; maxWidth = dp(190) }
        val content = column(if (click == null) row(text(i.name, 15f, bold = i.warning), value) else row(text(i.name, 15f, bold = i.warning), value, next()), gap = 3)
        if (i.detail.isNotEmpty()) content.addView(hint(i.detail).apply { setPadding(0, dp(3), 0, 0) })
        return card(content, click)
    }

    fun bar(fraction: Double) = ProgressBar(a, null, android.R.attr.progressBarStyleHorizontal).apply {
        max = 1000; progress = (fraction * 1000).toInt(); progressTintList = ColorStateList.valueOf(color(R.color.accent)); minimumHeight = dp(8)
    }

    fun scroll(content: View) = ScrollView(a).apply { content.setPadding(dp(16), dp(4), dp(16), dp(24)); addView(content); isFillViewport = false }

    /** Lista larga. Solo crea las filas que se ven. */
    fun list(adapter: Lines) = ListView(a).apply { this.adapter = adapter; divider = shape(R.color.line, 0); dividerHeight = 1; setPadding(dp(16), 0, dp(16), 0); clipToPadding = false; scrollBarStyle = View.SCROLLBARS_OUTSIDE_OVERLAY }

    inner class Lines(private val checks: Boolean, private val changed: () -> Unit, private val tap: (Line) -> Unit) : BaseAdapter() {
        var lines = emptyList<Line>()
            private set
        val chosen = LinkedHashSet<Any>()
        fun show(l: List<Line>) { lines = l; chosen.retainAll(l.map { it.item }.toSet()); notifyDataSetChanged(); changed() }
        override fun getCount() = lines.size
        override fun getItem(p: Int) = lines[p]
        override fun getItemId(p: Int) = p.toLong()
        override fun getView(p: Int, old: View?, parent: ViewGroup): View {
            val line = lines[p]
            val v = old as? LinearLayout ?: LinearLayout(a).apply {
                gravity = Gravity.CENTER_VERTICAL; minimumHeight = dp(56); setPadding(0, dp(8), 0, dp(8))
                addView(CheckBox(a).apply { buttonTintList = ColorStateList.valueOf(color(R.color.primary)); minimumWidth = dp(48); minimumHeight = dp(48) })
                addView(FrameLayout(a).apply {
                    background = shape(R.color.fillTeal, 8); clipToOutline = true; importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
                    addView(text("", 11f, R.color.primary, true).apply { gravity = Gravity.CENTER }, FrameLayout.LayoutParams(FILL, FILL))
                    addView(ImageView(a).apply { scaleType = ImageView.ScaleType.CENTER_CROP }, FrameLayout.LayoutParams(FILL, FILL))
                }, LinearLayout.LayoutParams(dp(44), dp(44)).apply { marginEnd = dp(12) })
                val texts = column(text("", 15f).apply { maxLines = 2; ellipsize = TextUtils.TruncateAt.MIDDLE }, text("", 13f, R.color.soft))
                addView(texts, LinearLayout.LayoutParams(0, WRAP, 1f))
                addView(text("", 14f, bold = true).apply { setPadding(dp(12), 0, 0, 0) })
            }
            val box = v.getChildAt(0) as CheckBox
            val frame = v.getChildAt(1) as FrameLayout
            val texts = v.getChildAt(2) as LinearLayout
            frame.visibility = if (line.picture == null) View.GONE else View.VISIBLE
            if (line.picture != null) {
                (frame.getChildAt(0) as TextView).text = line.picture.badge
                frame.background = if (line.picture.badge.isEmpty()) null else shape(R.color.fillTeal, 8)
                Pictures.show(frame.getChildAt(1) as ImageView, line.picture, dp(44))
            }
            box.setOnCheckedChangeListener(null)
            box.visibility = if (checks && line.checkable) View.VISIBLE else View.GONE
            box.isChecked = line.item in chosen
            box.contentDescription = line.title
            box.setOnCheckedChangeListener { _, on -> if (on) chosen.add(line.item) else chosen.remove(line.item); changed() }
            (texts.getChildAt(0) as TextView).apply { text = line.title; typeface = Typeface.create(if (line.header) "sans-serif-medium" else "sans-serif", Typeface.NORMAL) }
            (texts.getChildAt(1) as TextView).apply { text = line.detail; visibility = if (line.detail.isEmpty()) View.GONE else View.VISIBLE }
            (v.getChildAt(3) as TextView).text = line.end
            if (line.header) { v.setOnClickListener(null); v.isClickable = false } else v.setOnClickListener { tap(line) }
            return v
        }
    }
}

/** Barra partida en tipos, con un hueco entre ellos. Las cifras van debajo, en texto. */
class SplitBar(private val ui: Ui, private val parts: List<Pair<Long, Int>>) : View(ui.a) {
    private val paint = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG)
    private val clip = android.graphics.Path()

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onMeasure(w: Int, h: Int) = setMeasuredDimension(MeasureSpec.getSize(w), ui.dp(16))

    override fun onDraw(canvas: android.graphics.Canvas) {
        val total = parts.sumOf { it.first }.toFloat()
        if (total <= 0) return
        clip.reset(); clip.addRoundRect(0f, 0f, width.toFloat(), height.toFloat(), ui.dp(4).toFloat(), ui.dp(4).toFloat(), android.graphics.Path.Direction.CW)
        canvas.clipPath(clip)
        val gap = ui.dp(2).toFloat()
        var x = 0f
        for ((size, color) in parts) {
            val w = size / total * width
            paint.color = ui.color(color)
            if (w > gap) canvas.drawRect(x, 0f, x + w - gap, height.toFloat(), paint)
            x += w
        }
    }
}
