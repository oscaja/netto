// Analizador wifi: conexión actual, canales y redes cercanas.
package io.github.oscaja.netto

import android.Manifest
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView

class WifiPage(a: MainActivity) : GatedPage(a, "Analizador wifi") {
    private val scanner = WifiScanner(a.applicationContext)
    private val history = SignalHistory()
    private val clock = Handler(Looper.getMainLooper())
    private lateinit var status: TextView
    private lateinit var refresh: TextView
    private lateinit var link: LinearLayout
    private lateinit var signalTitle: TextView
    private lateinit var signal: SignalChart
    private lateinit var bands: LinearLayout
    private lateinit var advice: TextView
    private lateinit var chart: ChannelChart
    private lateinit var list: LinearLayout
    private lateinit var listTitle: TextView
    private var nets = emptyList<WifiNet>()
    private var now: Link? = null
    private var band = Band.GHZ2
    private var picked = false
    private var followed: WifiNet? = null
    private var running = false
    private var next = 0L
    private var limited = false

    override fun allowed() = scanner.ready()

    override fun gate(): View = when {
        !scanner.wifiOn() -> ask("El wifi está apagado", "Enciéndelo para ver las redes cercanas.") { a.launch(Intent(Settings.ACTION_WIFI_SETTINGS)) }
        !scanner.permitted() -> ui.scroll(ui.column(ui.card(ui.column(ui.text("Netto necesita el permiso de ubicación", 17f, bold = true),
            ui.hint("Android lo exige para ver las redes wifi cercanas, porque con ellas se puede saber dónde estás. En el aviso de Android elige «Precisa» y «Mientras se usa la aplicación».\n\nNetto no lee tu posición ni envía las redes a ningún sitio."),
            ui.button("Dar permiso", true) { a.requestPermissions(arrayOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION), 1) },
            ui.hint("Si al pulsar no aparece nada, Android ya no lo pregunta: actívalo en los ajustes de Netto, en Permisos, Ubicación."),
            ui.button("Abrir ajustes de Netto") { a.launch(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${a.packageName}"))) }, gap = 12))))
        else -> ask("Enciende la ubicación", "Aunque Netto ya tiene permiso, Android oculta las redes cercanas mientras la ubicación está apagada. Puedes volver a apagarla después.") { a.launch(Intent(Settings.ACTION_LOCATION_SOURCE_SETTINGS)) }
    }

    override fun main(): View {
        fun title(s: String) = ui.text(s, 17f, bold = true)
        status = ui.hint("Buscando redes…")
        refresh = ui.button("Buscar ahora") { scan() }
        link = ui.column(gap = 0)
        signalTitle = ui.text("Señal de tu conexión", 15f, bold = true)
        signal = SignalChart(ui)
        bands = LinearLayout(a)
        advice = ui.text("")
        chart = ChannelChart(ui)
        listTitle = title("Redes cercanas")
        list = ui.column()
        return ui.scroll(ui.column(status, refresh, ui.card(ui.column(title("Tu conexión"), link, signalTitle, signal, gap = 10)),
            ui.card(ui.column(title("Canales"), bands, advice, chart, ui.hint("Cada curva es una red: a lo ancho, los canales que ocupa; a lo alto, la fuerza con que llega. La tuya va rellena de color."), gap = 10)),
            listTitle, list, gap = 12))
    }

    override fun started() = resume()
    override fun again() = resume()

    override fun hidden() { running = false; clock.removeCallbacksAndMessages(null); scanner.stop() }

    private fun resume() {
        if (running) return
        running = true
        scanner.listen { fresh -> limited = !fresh; read() }
        read(); scan(); tick()
    }

    private fun scan() {
        next = System.currentTimeMillis() + EVERY
        limited = !scanner.scan()
        if (limited) read()
    }

    /** Cada segundo: la señal de tu conexión, la antigüedad de los datos y, cuando toca, otro escaneo. */
    private fun tick() {
        if (!running) return
        if (!scanner.ready()) { hidden(); shown(); return }
        val time = System.currentTimeMillis()
        val old = now
        now = scanner.link()?.also { history.add("propia", time, it.dbm) }
        if (now?.bssid != old?.bssid || now?.dbm != old?.dbm || now?.down != old?.down) showLink()
        drawSignal(time)
        showStatus(time)
        if (time >= next) scan()
        clock.postDelayed(::tick, 1000)
    }

    private fun read() {
        nets = scanner.nets()
        for (n in nets) history.add(n.bssid, n.seen, n.dbm)
        now = scanner.link()
        if (!picked) band = now?.let { Band.of(it.frequency) } ?: nets.firstOrNull()?.band ?: Band.GHZ2
        showLink(); showBand(); showList(); showStatus(System.currentTimeMillis())
    }

    private fun showStatus(time: Long) {
        val seen = nets.maxOfOrNull { it.seen }
        val age = seen?.let { maxOf(0, (time - it) / 1000) }
        val ago = age?.let { if (it < 60) "hace $it s" else "hace ${it / 60} min" }
        status.setTextColor(ui.color(if (age != null && age > 60) R.color.warn else R.color.soft))
        status.text = when {
            age == null && limited -> "Android no ha dejado buscar. Se volverá a intentar solo."
            age == null -> "Buscando redes…"
            limited || age > 60 -> "Datos de $ago, no son de ahora. Android solo deja buscar cuatro veces cada dos minutos; se volverá a intentar solo."
            else -> "Datos de $ago. Se actualiza solo cada medio minuto, lo que permite Android."
        }
    }

    private fun levelColor(dbm: Int) = when (Wifi.level(dbm)) { "Buena" -> R.color.green; "Normal" -> R.color.amber; else -> R.color.warn }

    private fun showLink() {
        link.removeAllViews()
        val l = now
        if (l == null) { link.addView(ui.hint("No estás conectado a ninguna red wifi.")); return }
        val net = nets.firstOrNull { it.bssid == l.bssid }
        val band = Band.of(l.frequency)
        fun add(name: String, value: String, color: Int = R.color.ink) {
            if (value.isEmpty()) return
            link.addView(ui.row(ui.hint(name), ui.text(value, 15f, color, true).apply { maxWidth = ui.dp(220); gravity = android.view.Gravity.END }), LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(6) })
        }
        add("Red", l.name)
        add("Señal", "${Wifi.level(l.dbm)}, ${l.dbm} dBm", levelColor(l.dbm))
        add("Canal", band?.let { "${it.channel(l.frequency)} · ${it.label}" + (net?.let { n -> " · ${n.width} MHz" } ?: "") }.orEmpty())
        add("Estándar", Wifi.standard(l.standard, band))
        add("Seguridad", net?.security.orEmpty(), if (net?.weak == true) R.color.warn else R.color.ink)
        add("Velocidad con el router", listOfNotNull(l.down.takeIf { it > 0 }?.let { "$it Mbps de bajada" }, l.up.takeIf { it > 0 }?.let { "$it de subida" }).joinToString(", "))
        add("BSSID", l.bssid)
        add("Dirección IP", l.address); add("Router", l.router); add("DNS", l.dns)
    }

    private fun drawSignal(time: Long) {
        val f = followed
        signalTitle.text = if (f == null) "Señal de tu conexión" else "Señal de ${f.label}"
        signal.show(history.of(f?.bssid ?: "propia"), time)
    }

    private fun showBand() {
        bands.removeAllViews()
        for (b in Band.entries) bands.addView(ui.button("${b.label} (${nets.count { it.band == b }})", b == band) { picked = true; band = b; showBand() }.apply { textSize = 13f; setPadding(ui.dp(4), ui.dp(8), ui.dp(4), ui.dp(8)); isSelected = b == band },
            LinearLayout.LayoutParams(0, WRAP, 1f).apply { if (b != Band.GHZ2) marginStart = ui.dp(6) })
        val here = nets.filter { it.band == band }
        if (nets.isEmpty()) advice.text = "Aún no hay redes que comparar."
        else {
            val r = Wifi.advise(nets, band, now?.name, now?.frequency)
            advice.text = (if (here.isEmpty()) "No se ve ninguna red en esta banda. " else "") + r.text + (if (r.change) " Se cambia en la configuración del router." else "") +
                if (band == Band.GHZ5) " No se recomiendan del 52 al 144: comparten uso con radares y el router puede tener que cambiar de canal." else ""
        }
        chart.show(here, band, now?.bssid)
    }

    private fun showList() {
        listTitle.text = "Redes cercanas: ${nets.size}"
        list.removeAllViews()
        for (n in nets) {
            val mine = n.bssid == now?.bssid
            val facts = listOf("Canal ${n.channel}", n.band!!.label, "${n.width} MHz", n.standard, n.security).filter { it.isNotEmpty() }.joinToString(" · ")
            list.addView(ui.card(ui.column(ui.row(ui.text(n.label + if (mine) " (conectado)" else "", 15f, bold = true), ui.text("${n.dbm} dBm", 15f, levelColor(n.dbm), true)), ui.hint(facts), ui.text(n.bssid, 12f, R.color.soft), gap = 3)) { details(n) },
                LinearLayout.LayoutParams(FILL, WRAP).apply { bottomMargin = ui.dp(8) })
        }
    }

    private fun details(n: WifiNet) {
        val half = n.width / 2
        val text = "Señal: ${Wifi.level(n.dbm)}, ${n.dbm} dBm\nCanal: ${n.channel}, de ${n.center - half} a ${n.center + half} MHz\nBanda: ${n.band!!.label}\nAncho: ${n.width} MHz\n" +
            (if (n.standard.isEmpty()) "" else "Estándar: ${n.standard}\n") + "Seguridad: ${n.security}\nBSSID: ${n.bssid}" + if (n.weak) "\n\nLo que envíes por esta red puede leerlo otra persona cercana si la web o la aplicación no lo cifra." else ""
        val mine = n.bssid == now?.bssid
        AlertDialog.Builder(a).setTitle(n.label).setMessage(text).setNegativeButton("Cerrar", null)
            .setPositiveButton(if (mine) "Ver mi señal" else "Seguir su señal") { _, _ -> followed = n.takeIf { !mine }; drawSignal(System.currentTimeMillis()); a.toast("Se ve en el gráfico de Tu conexión.") }.show()
    }

    private companion object { const val EVERY = 31_000L }
}

private const val TOP = -30f
private const val BOTTOM = -95f

/** Lo común de los dos gráficos: la escala de señal y sus líneas. */
abstract class DbmChart(protected val ui: Ui) : View(ui.a) {
    protected val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    protected val left = ui.dp(34).toFloat()
    protected val base get() = height - ui.dp(22).toFloat()
    protected fun y(dbm: Float) = ui.dp(10) + (TOP - dbm.coerceIn(BOTTOM, TOP)) / (TOP - BOTTOM) * (base - ui.dp(10))

    override fun onMeasure(w: Int, h: Int) = setMeasuredDimension(MeasureSpec.getSize(w), ui.dp(190))

    protected fun label(canvas: Canvas, s: String, x: Float, y: Float, align: Paint.Align, color: Int = R.color.soft) {
        paint.style = Paint.Style.FILL; paint.color = ui.color(color); paint.textAlign = align
        paint.textSize = 11 * resources.displayMetrics.density * resources.configuration.fontScale.coerceAtMost(1.3f)
        canvas.drawText(s, x, y, paint)
    }

    protected fun grid(canvas: Canvas) {
        for (dbm in listOf(-40, -60, -75, -90)) {
            paint.style = Paint.Style.STROKE; paint.strokeWidth = 1f; paint.color = ui.color(R.color.line)
            canvas.drawLine(left, y(dbm.toFloat()), width.toFloat(), y(dbm.toFloat()), paint)
            label(canvas, "$dbm", left - ui.dp(5), y(dbm.toFloat()) + ui.dp(4), Paint.Align.RIGHT)
        }
    }
}

/** Una curva por red. Solo se distingue la tuya: con muchas redes, un color para cada una no se podría leer. */
class ChannelChart(ui: Ui) : DbmChart(ui) {
    private var nets = emptyList<WifiNet>()
    private var band = Band.GHZ2
    private var own: String? = null

    fun show(nets: List<WifiNet>, band: Band, own: String?) {
        this.nets = nets; this.band = band; this.own = own
        contentDescription = "Canales de ${band.label}. " + if (nets.isEmpty()) "Sin redes." else nets.take(8).joinToString(". ") { "${it.label}, canal ${it.channel}, ${it.dbm} dBm" }
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val (from, to) = when (band) { Band.GHZ2 -> 2397f to 2487f; Band.GHZ5 -> 5160f to 5855f; Band.GHZ6 -> 5925f to 6445f }
        fun x(mhz: Float) = left + (mhz - from) / (to - from) * (width - left)
        grid(canvas)
        val ticks = when (band) { Band.GHZ2 -> listOf(1, 3, 6, 9, 11, 13); Band.GHZ5 -> listOf(36, 52, 64, 100, 116, 132, 149, 165); Band.GHZ6 -> listOf(5, 21, 37, 53, 69, 85) }
        for (t in ticks) label(canvas, "$t", x(band.frequency(t).toFloat()), height - ui.dp(5).toFloat(), Paint.Align.CENTER)
        canvas.save(); canvas.clipRect(left, 0f, width.toFloat(), base)
        for (n in nets.sortedBy { it.bssid == own }) {
            val mine = n.bssid == own
            val start = x(n.center - n.width / 2f); val end = x(n.center + n.width / 2f); val top = y(n.dbm.toFloat())
            val edge = (end - start) * 0.15f
            val path = Path().apply { moveTo(start, base); cubicTo(start + edge / 2, top, start + edge, top, start + edge * 2, top); lineTo(end - edge * 2, top); cubicTo(end - edge, top, end - edge / 2, top, end, base) }
            paint.color = ui.color(if (mine) R.color.accent else R.color.soft)
            paint.style = Paint.Style.FILL; paint.alpha = if (mine) 90 else 18; canvas.drawPath(path, paint)
            paint.style = Paint.Style.STROKE; paint.alpha = if (mine) 255 else 130; paint.strokeWidth = ui.dp(if (mine) 2 else 1).toFloat(); canvas.drawPath(path, paint)
        }
        canvas.restore()
        // Nombres de la tuya y de las más fuertes, solo donde caben sin pisarse.
        val used = ArrayList<android.graphics.RectF>()
        for (n in nets.sortedWith(compareByDescending<WifiNet> { it.bssid == own }.thenByDescending { it.dbm })) {
            if (used.size == 5) break
            val name = if (n.label.length > 16) n.label.take(15) + "…" else n.label
            paint.textSize = 11 * resources.displayMetrics.density * resources.configuration.fontScale.coerceAtMost(1.3f)
            val half = paint.measureText(name) / 2
            val cx = x(n.center.toFloat()).coerceIn(left + half, maxOf(left + half, width - half)); val cy = maxOf(y(n.dbm.toFloat()) - ui.dp(4), ui.dp(11).toFloat())
            val box = android.graphics.RectF(cx - half - 4, cy - ui.dp(12), cx + half + 4, cy + ui.dp(3))
            if (used.any { android.graphics.RectF.intersects(it, box) }) continue
            used += box
            label(canvas, name, cx, cy, Paint.Align.CENTER, R.color.ink)
        }
        if (nets.isEmpty()) label(canvas, "Sin redes en esta banda", (left + width) / 2, base / 2, Paint.Align.CENTER)
    }
}

/** La señal de una red en los últimos dos minutos. */
class SignalChart(ui: Ui) : DbmChart(ui) {
    private var points = emptyList<Pair<Long, Int>>()
    private var now = 0L

    fun show(points: List<Pair<Long, Int>>, now: Long) {
        this.points = points; this.now = now
        contentDescription = if (points.isEmpty()) "Sin datos de señal" else "Señal actual ${points.last().second} dBm. En los últimos minutos, entre ${points.minOf { it.second }} y ${points.maxOf { it.second }}"
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        grid(canvas)
        val right = width - ui.dp(6).toFloat()
        fun x(time: Long) = right - (now - time) / SPAN.toFloat() * (right - left)
        label(canvas, "hace 2 min", left, height - ui.dp(5).toFloat(), Paint.Align.LEFT); label(canvas, "ahora", right, height - ui.dp(5).toFloat(), Paint.Align.RIGHT)
        val shown = points.filter { it.first >= now - SPAN }
        if (shown.isEmpty()) { label(canvas, "Aún no hay datos", (left + width) / 2, base / 2, Paint.Align.CENTER); return }
        paint.color = ui.color(R.color.accent); paint.strokeWidth = ui.dp(2).toFloat(); paint.style = Paint.Style.STROKE; paint.strokeJoin = Paint.Join.ROUND
        val path = Path()
        shown.forEachIndexed { i, (t, d) -> if (i == 0) path.moveTo(x(t), y(d.toFloat())) else path.lineTo(x(t), y(d.toFloat())) }
        canvas.drawPath(path, paint)
        paint.style = Paint.Style.FILL
        canvas.drawCircle(x(shown.last().first), y(shown.last().second.toFloat()), ui.dp(4).toFloat(), paint)
    }

    private companion object { const val SPAN = 120_000L }
}
