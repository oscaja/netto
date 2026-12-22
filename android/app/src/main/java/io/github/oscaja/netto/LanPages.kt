// Dispositivos conectados, estabilidad de la conexión y cobertura por habitaciones.
package io.github.oscaja.netto

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.os.Handler
import android.os.Looper
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import android.system.StructPollfd
import android.view.View
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import java.io.File
import java.io.IOException
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.SocketException
import java.util.concurrent.Callable
import java.util.concurrent.Executors
import org.json.JSONArray
import org.json.JSONObject

/** La red local a la que está conectado el móvil, por wifi o por cable. */
class LocalNet(val network: Network, val own: String, val prefix: Int, val router: String, val card: String, val wifi: Boolean) {
    companion object {
        @Suppress("DEPRECATION") // con una VPN activa, la red principal no es la del wifi: hay que mirarlas todas
        fun find(c: Context): LocalNet? {
            val cm = c.getSystemService(ConnectivityManager::class.java)
            for (net in cm.allNetworks) {
                val caps = cm.getNetworkCapabilities(net) ?: continue
                val wifi = caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)
                if (caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN) || !wifi && !caps.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) continue
                val p: LinkProperties = cm.getLinkProperties(net) ?: continue
                val own = p.linkAddresses.firstOrNull { it.address is Inet4Address } ?: continue
                val router = p.routes.firstOrNull { it.isDefaultRoute && it.gateway is Inet4Address }?.gateway?.hostAddress.orEmpty()
                return LocalNet(net, own.address.hostAddress.orEmpty(), own.prefixLength, router, p.interfaceName.orEmpty(), wifi)
            }
            return null
        }
    }
}

class LanPage(a: MainActivity) : Page(a, "Dispositivos conectados") {
    private val macs = MacReader(a.applicationContext)
    private lateinit var macTitle: TextView
    private lateinit var macDetail: TextView
    private lateinit var note: TextView
    private val store = LanStore(File(a.filesDir, "dispositivos.json"))
    private lateinit var status: TextView
    private lateinit var alert: LinearLayout
    private lateinit var rows: LinearLayout
    private lateinit var search: TextView
    private lateinit var forget: TextView
    private var job: Cancel? = null
    private var key = ""

    override fun build(): View {
        status = ui.hint("Pulsa Buscar dispositivos para ver qué hay en tu red.")
        search = ui.button("Buscar dispositivos", true) { job?.let { it.cancel(); end("Detenido.") } ?: start() }
        forget = ui.button("Olvidar la lista") {
            a.confirm("¿Olvidar la lista?", "La próxima búsqueda en esta red volverá a dar todo por conocido.", "Olvidar") { store.forget(key); rows.removeAllViews(); alert.removeAllViews(); ui.enable(forget, false); status.text = "Lista olvidada." }
        }
        ui.enable(forget, false)
        alert = ui.column(); rows = ui.column()
        macTitle = ui.text("", 15f, bold = true); macDetail = ui.hint(""); note = ui.hint("")
        return ui.scroll(ui.column(ui.hint("Busca solo en tu propia red y solo cuando lo pulsas. La lista se guarda en este móvil y no se envía a ningún sitio."),
            search, status, alert, rows, note, ui.card(ui.column(macTitle, macDetail, gap = 3)) { a.open("MAC de los dispositivos") }, forget, gap = 12))
    }

    override fun shown() {
        val on = macs.wanted
        val ready = on && macs.state() == MacReader.State.READY
        macTitle.text = if (ready) "MAC de los dispositivos: activado" else if (on) "MAC de los dispositivos: falta un paso" else "Ver la MAC de los dispositivos"
        macDetail.text = if (ready) "Se lee con Shizuku. Toca para cambiarlo." else if (on) "Shizuku está parado o sin autorizar. Toca para ver qué falta." else "Opción avanzada. Necesita otra aplicación, Shizuku. Toca para ver los pasos."
        note.text = (if (on) "«Dirección privada» quiere decir que el equipo usa una MAC inventada para esta red y oculta su fabricante. Donde pone «MAC no disponible», el móvil no la ha recibido."
            else "Android no deja ver la dirección física de los otros equipos. Por eso el fabricante solo sale si el equipo lo dice, y Netto reconoce a cada uno por el nombre o el identificador que anuncia. Los que no anuncian nada salen como «Sin identificar» y no se puede saber si son nuevos.") + " Un equipo dormido puede no aparecer."
    }

    private fun end(text: String) { job = null; search.text = "Buscar dispositivos"; status.text = text }

    private fun start() {
        val net = LocalNet.find(a)
        if (net == null) { status.text = "Conéctate a un wifi para buscar. Con datos móviles no hay red local."; return }
        val (addresses, whole) = Lan.addresses(net.own, net.prefix)
        if (addresses.isEmpty()) { status.text = "Esta red no es privada, así que Netto no busca en ella."; return }
        val mine = Cancel()
        job = mine
        search.text = "Detener"
        status.text = "Buscando…"
        val name = WifiScanner(a.applicationContext).link()?.name.orEmpty()
        key = if (net.wifi && name.isNotEmpty()) "wifi:$name" else "red:${net.router}/${net.prefix}"
        val network = key
        val finder = LanSearch({ net.network.socketFactory.createSocket() }, { DatagramSocket().also { net.network.bindSocket(it) } }, try { NetworkInterface.getByName(net.card) } catch (_: SocketException) { null })
        a.work(mine, {
            var found = finder.run(net.own, net.router, addresses, mine) { n, all -> if (n % 10 == 0) a.runOnUiThread { if (job === mine) status.text = "Buscando: $n de $all direcciones…" } }
            val table = if (macs.wanted) macs.read()?.let { Lan.parseArp(it, net.card) } else null
            mine.check()
            if (table != null) found = Lan.withMacs(found, table, addresses, macs.makers(table.map { it.mac }))
            val before = store.read(network)
            val (shown, keep) = Lan.compare(before, found, System.currentTimeMillis(), table != null)
            store.write(network, keep)
            Triple(shown, before == null, table != null)
        }, { end("No se ha podido buscar: $it") }) { (shown, first, read) ->
            val here = shown.count { it.presence != Presence.AWAY }
            end(count(here, "equipo conectado.", "equipos conectados.") + (if (first) " Es la primera búsqueda en esta red: todos quedan como conocidos." else "") + (if (whole) "" else " Tu red es muy grande: solo se han mirado las 254 direcciones cercanas.") + if (macs.wanted && !read) " No se han podido leer las MAC: comprueba que Shizuku está en marcha." else "")
            show(shown, read); shown()
        }
    }

    private fun show(list: List<Seen>, read: Boolean) {
        alert.removeAllViews(); rows.removeAllViews()
        ui.enable(forget, true)
        val fresh = list.count { it.presence == Presence.NEW }
        if (fresh > 0) alert.addView(ui.card(ui.column(ui.text(count(fresh, "equipo nuevo", "equipos nuevos"), 17f, R.color.warn, true), ui.hint("Si no lo reconoces, cambia la contraseña del wifi."),
            ui.button("Marcar como conocidos") {
                store.write(key, store.read(key).orEmpty().map { Neighbor(it.ip, it.name, it.maker, it.ids, it.seen, true) })
                show(list.map { if (it.presence == Presence.NEW) Seen(it.ip, it.name, it.maker, Presence.HERE, it.role, it.identified, it.mac) else it }, read)
            }, gap = 8)))
        for (d in list) {
            val title = d.name.ifEmpty { d.role.ifEmpty { "Sin nombre" } }
            val detail = listOf(if (d.name.isEmpty()) "" else d.role, d.ip, d.maker, if (d.identified) "" else "Sin identificar").filter { it.isNotEmpty() }.joinToString(" · ")
            val mac = if (d.mac.isNotEmpty()) "\nMAC ${d.mac}" else if (read && d.role != "Este móvil") "\nMAC no disponible" else ""
            rows.addView(ui.card(ui.column(ui.row(ui.text(title, 15f, if (d.presence == Presence.AWAY) R.color.soft else R.color.ink, true),
                ui.text(d.presence.label, 14f, when (d.presence) { Presence.NEW -> R.color.warn; Presence.HERE -> R.color.green; Presence.AWAY -> R.color.soft }, true)), ui.hint(detail + mac), gap = 3)), LinearLayout.LayoutParams(FILL, WRAP).apply { bottomMargin = ui.dp(8) })
        }
    }

    override fun hidden() { job?.let { it.cancel(); end("Búsqueda detenida al salir de la pantalla.") } }
}

/** Un ping sin permisos especiales: Android deja enviar este tipo de mensaje a cualquier aplicación. */
class Pinger(private val network: Network) {
    /** Milisegundos, o null si no responde en un segundo. */
    fun ping(address: String, number: Int): Double? {
        val fd = try { Os.socket(OsConstants.AF_INET, OsConstants.SOCK_DGRAM, OsConstants.IPPROTO_ICMP) } catch (_: ErrnoException) { return null }
        try {
            network.bindSocket(fd)
            val seq = number and 0xFFFF
            val packet = ByteArray(16).also { it[0] = 8; it[6] = (seq shr 8).toByte(); it[7] = seq.toByte() }
            val start = System.nanoTime()
            Os.sendto(fd, packet, 0, packet.size, 0, InetAddress.getByName(address), 0)
            val buffer = ByteArray(256)
            while (true) {
                val left = 1000 - ((System.nanoTime() - start) / 1_000_000).toInt()
                if (left <= 0) return null
                val poll = StructPollfd().also { it.fd = fd; it.events = OsConstants.POLLIN.toShort() }
                if (Os.poll(arrayOf(poll), left) == 0) return null
                val n = Os.read(fd, buffer, 0, buffer.size)
                if (n >= 8 && buffer[0].toInt() == 0 && buffer[6] == packet[6] && buffer[7] == packet[7]) return (System.nanoTime() - start) / 1e6
            }
        } catch (_: ErrnoException) { return null } catch (_: IOException) { return null } finally { try { Os.close(fd) } catch (_: ErrnoException) { } }
    }

    fun connect(address: String): Double? = try {
        val start = System.nanoTime()
        network.socketFactory.createSocket().use { it.connect(InetSocketAddress(address, 443), 1000) }
        (System.nanoTime() - start) / 1e6
    } catch (_: IOException) { null }
}

class StabilityPage(a: MainActivity) : Page(a, "Estabilidad de la conexión") {
    private lateinit var status: TextView
    private lateinit var result: LinearLayout
    private lateinit var short: TextView
    private lateinit var long: TextView
    private lateinit var charts: LinearLayout
    private lateinit var router: BeatChart
    private lateinit var internet: BeatChart
    private var job: Cancel? = null
    private var reason = ""

    override fun build(): View {
        status = ui.hint("Mide cada segundo lo que tardan en responder tu router e internet, y dice si falla tu wifi o tu operador. Gasta muy pocos datos.")
        short = ui.button("Medir estabilidad (3 minutos)", true) { job?.let { reason = "Medición detenida."; it.cancel() } ?: run(3) }
        long = ui.button("Medir 15 minutos") { run(15) }
        result = ui.column()
        router = BeatChart(ui); internet = BeatChart(ui)
        charts = ui.column(ui.card(ui.column(ui.text("Router", 15f, bold = true), router, ui.text("Internet", 15f, bold = true), internet, ui.hint("Milisegundos que tarda en responder. Las marcas de abajo son los segundos sin respuesta."), gap = 8))).apply { visibility = View.GONE }
        return ui.scroll(ui.column(ui.hint("Quédate en esta pantalla y en el sitio donde notas el problema. Para comparar, repite la medición junto al router."), short, long, status, result, charts, gap = 12))
    }

    override fun hidden() { if (job != null) { reason = "Medición detenida al salir de la pantalla."; job?.cancel() } }

    private fun run(minutes: Int) {
        val cm = a.getSystemService(ConnectivityManager::class.java)
        val local = LocalNet.find(a)
        val active = local?.network ?: cm.activeNetwork
        if (active == null) { status.text = "No hay conexión que medir."; return }
        val mine = Cancel()
        job = mine; reason = ""
        val total = minutes * 60
        short.text = "Detener"; ui.enable(long, false)
        result.removeAllViews(); charts.visibility = View.VISIBLE
        view.keepScreenOn = true
        val beats = ArrayList<Beat>()
        val screen = cancel
        a.work(screen, {
            val pinger = Pinger(active)
            val pool = Executors.newFixedThreadPool(3)
            try {
                // Hay redes que bloquean los ping a internet: entonces se mide lo que tarda en abrirse una conexión.
                val byPing = (1..3).any { pinger.ping("1.1.1.1", it) != null || pinger.ping("9.9.9.9", it) != null } || pinger.connect("1.1.1.1") == null
                val begin = System.nanoTime()
                for (n in 0 until total) {
                    while (!mine.cancelled && (System.nanoTime() - begin) / 1_000_000 < n * 1000L) Thread.sleep(20)
                    if (mine.cancelled) break
                    if (cm.getNetworkCapabilities(active) == null) { reason = "La conexión ha cambiado y la medición se ha parado."; break }
                    val r = pool.submit(Callable { local?.router?.takeIf { it.isNotEmpty() }?.let { pinger.ping(it, n + 10) } })
                    val i1 = pool.submit(Callable { if (byPing) pinger.ping("1.1.1.1", n + 10) else pinger.connect("1.1.1.1") })
                    val i2 = pool.submit(Callable { if (byPing) pinger.ping("9.9.9.9", n + 10) else null })
                    val beat = Beat(r.get(), i1.get() ?: i2.get())
                    if (mine.cancelled) break
                    a.runOnUiThread { if (job === mine && !screen.cancelled) { beats += beat; progress(beats, total, local == null) } }
                }
            } finally { pool.shutdownNow() }
        }, { finish("No se ha podido medir: $it") }) {
            val verdict = Stability.judge(beats, local == null, local != null && !local.wifi)
            finish(reason.ifEmpty { "Medición terminada." } + " ${count(beats.size, "medida", "medidas")}." + if (verdict == null) " Hacen falta ${Stability.ENOUGH} para sacar una conclusión." else "")
            if (verdict != null) show(verdict, local == null)
        }
    }

    private fun finish(text: String) { job = null; short.text = "Medir estabilidad (3 minutos)"; ui.enable(long, true); status.text = text; view.keepScreenOn = false }

    private fun progress(beats: List<Beat>, total: Int, mobile: Boolean) {
        val left = total - beats.size
        status.text = "Midiendo: quedan ${left / 60}:${"%02d".format(left % 60)}."
        val top = beats.flatMap { listOfNotNull(it.router, it.internet) }.maxOrNull() ?: 0.0
        router.show("Router", beats.map { it.router }, total, top, mobile || beats.all { it.router == null })
        internet.show("Internet", beats.map { it.internet }, total, top, false)
    }

    private fun show(v: Verdict, mobile: Boolean) {
        val box = ui.column(ui.text(v.title, 19f, if (v.good) R.color.green else R.color.warn, true), ui.hint(v.detail), gap = 6)
        fun add(name: String, s: PingStats, answers: Boolean) {
            box.addView(ui.row(ui.text(name, 15f, bold = true), ui.text(if (answers) s.level.label else "No responde a la medición", 15f, when { !answers -> R.color.soft; s.level == Level.GOOD -> R.color.green; s.level == Level.FAIR -> R.color.amber; else -> R.color.warn }, true)), LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(10) })
            if (answers) box.addView(ui.hint("Latencia ${s.latency?.let { "%.0f ms".format(it) } ?: "sin datos"} · Variación ${"%.0f ms".format(s.variation)} · Pérdida ${"%.1f".format(spanish, s.loss)} % · ${count(s.cuts, "corte", "cortes")}"))
        }
        if (!mobile) add("Router", v.router, v.router.latency != null)
        add("Internet", v.internet, true)
        result.removeAllViews(); result.addView(ui.card(box))
    }
}

/** La latencia segundo a segundo. Los dos gráficos usan la misma escala para poder compararlos. */
class BeatChart(private val ui: Ui) : View(ui.a) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private var values = emptyList<Double?>()
    private var total = 180
    private var top = 50.0
    private var silent = false

    fun show(name: String, values: List<Double?>, total: Int, max: Double, silent: Boolean) {
        this.values = values.toList(); this.total = total; this.silent = silent
        top = listOf(50.0, 100.0, 200.0, 500.0).firstOrNull { it >= max } ?: 1000.0
        contentDescription = "$name: ${values.count { it == null }} segundos sin respuesta de ${values.size}"
        invalidate()
    }

    override fun onMeasure(w: Int, h: Int) = setMeasuredDimension(MeasureSpec.getSize(w), ui.dp(110))

    override fun onDraw(canvas: Canvas) {
        val left = ui.dp(38).toFloat(); val base = height - ui.dp(12).toFloat(); val high = ui.dp(8).toFloat()
        fun x(i: Int) = left + (i + 0.5f) * (width - left) / total
        fun y(v: Double) = base - (minOf(v, top) / top).toFloat() * (base - high)
        paint.textSize = 11 * resources.displayMetrics.density * resources.configuration.fontScale.coerceAtMost(1.3f)
        for (v in listOf(0.0, top / 2, top)) {
            paint.style = Paint.Style.STROKE; paint.strokeWidth = 1f; paint.color = ui.color(R.color.line); canvas.drawLine(left, y(v), width.toFloat(), y(v), paint)
            paint.style = Paint.Style.FILL; paint.color = ui.color(R.color.soft); paint.textAlign = Paint.Align.RIGHT; canvas.drawText("%.0f".format(v), left - ui.dp(5), y(v) + ui.dp(4), paint)
        }
        if (silent) { paint.textAlign = Paint.Align.CENTER; canvas.drawText("No responde a la medición", (left + width) / 2, (base + high) / 2, paint); return }
        paint.strokeCap = Paint.Cap.ROUND
        values.forEachIndexed { i, v ->
            if (v == null) { paint.color = ui.color(R.color.warn); paint.strokeWidth = maxOf(ui.dp(2).toFloat(), (width - left) / total); canvas.drawLine(x(i), base + ui.dp(4), x(i), base + ui.dp(10), paint); return@forEachIndexed }
            paint.color = ui.color(R.color.accent); paint.strokeWidth = ui.dp(2).toFloat()
            val before = values.getOrNull(i - 1)
            if (before == null) canvas.drawPoint(x(i), y(v), paint) else canvas.drawLine(x(i - 1), y(before), x(i), y(v), paint)
        }
    }
}

class CoveragePage(a: MainActivity) : Page(a, "Cobertura por habitaciones") {
    private val file = File(a.filesDir, "cobertura.json")
    private val scanner = WifiScanner(a.applicationContext)
    private val clock = Handler(Looper.getMainLooper())
    private lateinit var live: TextView
    private lateinit var place: EditText
    private lateinit var measure: TextView
    private lateinit var summary: TextView
    private lateinit var rows: LinearLayout
    private lateinit var clear: TextView
    private var spots = emptyList<Spot>()
    private var samples: ArrayList<Int>? = null
    private var ticking = false
    private var band = ""

    override fun build(): View {
        live = ui.text("", 17f, bold = true)
        place = EditText(a).apply {
            hint = "Sitio, por ejemplo Salón"; textSize = 16f; setTextColor(ui.color(R.color.ink)); setHintTextColor(ui.color(R.color.soft)); setSingleLine(); minHeight = ui.dp(48)
            filters = arrayOf(android.text.InputFilter.LengthFilter(30)); inputType = android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_FLAG_CAP_SENTENCES; imeOptions = EditorInfo.IME_ACTION_DONE
        }
        measure = ui.button("Medir aquí", true, ::start)
        summary = ui.text("")
        rows = ui.column()
        clear = ui.button("Empezar de cero") { a.confirm("¿Borrar todas las medidas?", "Se borran los ${spots.size} sitios que has medido.", "Borrar") { spots = emptyList(); save() } }
        spots = read()
        show()
        return ui.scroll(ui.column(ui.hint("Ve a cada habitación, escribe su nombre y pulsa Medir aquí. Quédate quieto unos segundos, con el móvil como lo usas normalmente. Conéctate siempre al mismo wifi."),
            ui.card(ui.column(live, place, measure, gap = 10)), summary, rows, clear, gap = 12))
    }

    override fun shown() { if (!ticking) { ticking = true; tick() } }

    override fun hidden() {
        ticking = false; clock.removeCallbacksAndMessages(null)
        if (samples != null) { samples = null; idle() }
    }

    private fun idle() { ui.enable(measure, true); ui.enable(place, true); measure.text = "Medir aquí" }

    private fun start() {
        val name = place.text.toString().trim()
        if (name.isEmpty()) { place.error = "Escribe dónde estás"; place.requestFocus(); return }
        if (scanner.link() == null) { a.toast("Conéctate al wifi para medir."); return }
        a.getSystemService(InputMethodManager::class.java).hideSoftInputFromWindow(place.windowToken, 0)
        samples = ArrayList(); ui.enable(measure, false); ui.enable(place, false)
    }

    /** Android renueva la señal cada pocos segundos: por eso se mide durante ocho. */
    private fun tick() {
        if (!ticking) return
        val link = scanner.link()
        live.text = if (link == null) "No estás conectado a ningún wifi." else "Señal aquí: ${Wifi.level(link.dbm)}, ${link.dbm} dBm"
        live.setTextColor(ui.color(if (link == null) R.color.soft else color(link.dbm)))
        samples?.let { list ->
            if (link == null) { samples = null; idle(); a.toast("Se ha perdido el wifi. Repite la medida.") }
            else {
                list += link.dbm; band = Band.of(link.frequency)?.label.orEmpty()
                measure.text = "Midiendo… ${SECONDS - list.size}"
                if (list.size >= SECONDS) {
                    val name = place.text.toString().trim()
                    spots = spots.filter { !it.place.equals(name, true) } + Spot(name, Coverage.median(list), band, System.currentTimeMillis())
                    samples = null; place.text.clear(); idle(); save()
                }
            }
        }
        clock.postDelayed(::tick, 1000)
    }

    private fun color(dbm: Int) = when (Wifi.level(dbm)) { "Buena" -> R.color.green; "Normal" -> R.color.amber; else -> R.color.warn }

    private fun show() {
        summary.text = Coverage.summary(spots)
        ui.enable(clear, spots.isNotEmpty())
        rows.removeAllViews()
        for (s in spots.sortedBy { it.dbm }) rows.addView(ui.card(ui.column(ui.row(ui.text(s.place, 16f, bold = true), ui.text(Wifi.level(s.dbm), 15f, color(s.dbm), true)),
            ui.bar((s.dbm + 95) / 65.0).apply { progressTintList = android.content.res.ColorStateList.valueOf(ui.color(color(s.dbm))) }, ui.hint(listOf("${s.dbm} dBm", s.band).filter { it.isNotEmpty() }.joinToString(" · ")), gap = 5)) {
            a.confirm("¿Quitar ${s.place}?", "Se borra su medida. También puedes medirlo otra vez con el mismo nombre.", "Quitar") { spots = spots - s; save() }
        }, LinearLayout.LayoutParams(FILL, WRAP).apply { bottomMargin = ui.dp(8) })
    }

    private fun save() {
        val list = JSONArray()
        for (s in spots) list.put(JSONObject().put("sitio", s.place).put("dbm", s.dbm).put("banda", s.band).put("fecha", s.time))
        file.writeText(list.toString()); show()
    }

    private fun read(): List<Spot> = try { JSONArray(file.readText()).let { l -> (0 until l.length()).map { l.getJSONObject(it) }.map { Spot(it.getString("sitio"), it.getInt("dbm"), it.getString("banda"), it.getLong("fecha")) } } } catch (_: Exception) { emptyList() }

    private companion object { const val SECONDS = 8 }
}
