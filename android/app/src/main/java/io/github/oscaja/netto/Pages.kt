// Inicio, menús por pasos, revisión, equipo, batería, seguridad, historial y novedades.
package io.github.oscaja.netto

import android.content.Intent
import android.net.Uri
import android.provider.Settings
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView

/** Todas las secciones. Aquí se añaden más. */
object Pages {
    class Step(val name: String, val detail: String, val icon: Int, val fill: Int, val tint: Int, val sections: List<String>)

    val steps = listOf(
        Step("1. Revisar", "Comprueba cómo está el equipo.", R.drawable.ic_check, R.color.fillTeal, R.color.primary, listOf("Revisión", "Seguridad")),
        Step("2. Actualizar", "Pon al día Android y tus aplicaciones.", R.drawable.ic_update, R.color.fillBlue, R.color.blue, listOf("Actualizaciones")),
        Step("3. Limpiar", "Libera espacio y quita lo que no usas.", R.drawable.ic_clean, R.color.fillGreen, R.color.green, listOf("Limpieza", "Archivos grandes", "Duplicados", "Almacenamiento", "Aplicaciones", "Papelera")),
        Step("4. Batería y equipo", "Mira su estado y sus componentes.", R.drawable.ic_battery, R.color.fillAmber, R.color.amber, listOf("Batería", "Equipo")))

    val details = mapOf(
        "Revisión" to "Comprueba todo con un toque y te lleva a lo que necesita atención",
        "Seguridad" to "Parche, bloqueo, cifrado y permisos delicados",
        "Limpieza" to "Temporales, miniaturas, instaladores, papelera de Android y caché",
        "Archivos grandes" to "Localiza archivos de más de 100 MB",
        "Duplicados" to "Encuentra archivos con contenido idéntico",
        "Almacenamiento" to "Muestra qué carpetas ocupan más y permite recorrerlas",
        "Aplicaciones" to "Cuánto ocupan, cuándo las usaste y cómo quitarlas",
        "Papelera" to "Recupera lo que has quitado con Netto o bórralo del todo",
        "Batería" to "Carga, estado, temperatura y ciclos",
        "Equipo" to "Modelo, procesador, memoria y pantalla")

    fun create(a: MainActivity, name: String): Page? = when (name) {
        MainActivity.HOME -> HomePage(a)
        "Revisión" -> ReviewPage(a)
        "Seguridad" -> InfoPage(a, name, "Lo que Android permite comprobar. Netto no cambia nada: te lleva al ajuste.") { a.device.security() }
        "Actualizaciones" -> UpdatesPage(a)
        "Limpieza" -> CleanPage(a)
        "Archivos grandes" -> LargePage(a)
        "Duplicados" -> DuplicatesPage(a)
        "Almacenamiento" -> MapPage(a)
        "Aplicaciones" -> AppsPage(a)
        "Papelera" -> TrashPage(a)
        "Batería" -> InfoPage(a, name, "Android no comunica la capacidad que le queda a la batería, así que Netto no la estima.",
            listOf("Uso de la batería" to Intent(Intent.ACTION_POWER_USAGE_SUMMARY), "Ahorro de batería" to Intent(Settings.ACTION_BATTERY_SAVER_SETTINGS))) { a.device.battery() }
        "Equipo" -> InfoPage(a, name, "") { a.device.about() }
        "Red" -> NetworkPage(a)
        "Analizador wifi" -> WifiPage(a)
        "Dispositivos conectados" -> LanPage(a)
        "MAC de los dispositivos" -> MacPage(a)
        "Estabilidad de la conexión" -> StabilityPage(a)
        "Cobertura por habitaciones" -> CoveragePage(a)
        "Permisos" -> PermissionsPage(a)
        "Historial" -> HistoryPage(a)
        else -> steps.firstOrNull { it.name == name }?.let { StepPage(a, it) }
    }
}

class HomePage(a: MainActivity) : Page(a, MainActivity.HOME) {
    private lateinit var netTitle: TextView
    private lateinit var netDetail: TextView
    private lateinit var update: LinearLayout
    private var loading = false

    override fun build(): View {
        netTitle = ui.text("Comprobando la red…", 17f, bold = true)
        netDetail = ui.hint("")
        update = LinearLayout(a).apply { visibility = View.GONE }
        val body = ui.column(ui.text("¿Qué quieres hacer?", 20f, bold = true), ui.hint("Para un mantenimiento completo, sigue los pasos del 1 al 4."), update, gap = 4)
        fun add(v: View) = body.addView(v, LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(12) })
        for (s in Pages.steps) add(ui.card(ui.iconRow(ui.icon(s.icon, s.fill, s.tint),
            ui.column(ui.text(s.name, 17f, bold = true), ui.text(s.detail, 14f), ui.text(s.sections.joinToString(" · "), 13f, R.color.soft), gap = 3))) {
            a.open(s.sections.singleOrNull() ?: s.name)
        })
        add(ui.card(ui.column(ui.iconRow(ui.icon(R.drawable.ic_network, R.color.fillTeal, R.color.primary), ui.column(netTitle, netDetail, gap = 3)),
            ui.button("Red y herramientas") { a.open("Red") }, ui.button("Analizador wifi") { a.open("Analizador wifi") }, gap = 12)))
        add(ui.button("Permisos") { a.open("Permisos") })
        add(ui.button("Historial") { a.open("Historial") })
        add(ui.hint("Netto ${version(a)} · Código abierto").apply { gravity = android.view.Gravity.CENTER; setPadding(0, ui.dp(8), 0, 0) })
        a.work(cancel, { Releases.latest() }, {}) { r -> if (r != null && Releases.compare(r.version, version(a)) > 0) {
            update.addView(ui.card(ui.column(ui.text("Hay una versión nueva de Netto: ${r.version}", 15f, bold = true), ui.text("Ver novedades y descargar", 14f, R.color.primary, true), gap = 4)) { a.open("Actualizaciones") }, LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(8) })
            update.visibility = View.VISIBLE
        } }
        return ui.scroll(body)
    }

    override fun shown() {
        if (loading) return
        loading = true
        a.work(cancel, { a.device.network() }, { loading = false; netTitle.text = "No se ha podido comprobar la red"; netDetail.text = it }) {
            loading = false; netTitle.text = it[0].value; netDetail.text = it[0].detail
        }
    }
}

fun version(a: MainActivity): String = a.packageManager.getPackageInfo(a.packageName, 0).versionName ?: "0"

class StepPage(a: MainActivity, private val step: Pages.Step) : Page(a, step.name) {
    override fun build() = ui.scroll(ui.column(*step.sections.map { s ->
        ui.card(ui.column(ui.text(s, 17f, bold = true), ui.hint(Pages.details[s] ?: ""), gap = 3)) { a.open(s) }
    }.toTypedArray(), gap = 12))
}

/** Filas de información que se leen al abrir. */
open class InfoPage(a: MainActivity, title: String, private val note: String, private val links: List<Pair<String, Intent>> = emptyList(), private val load: () -> List<Info>) : Page(a, title) {
    private lateinit var rows: LinearLayout
    private var loading = false

    override fun build(): View {
        rows = ui.column(ui.hint("Comprobando…"))
        val body = ui.column(gap = 0)
        if (note.isNotEmpty()) body.addView(ui.hint(note).apply { setPadding(0, 0, 0, ui.dp(12)) })
        body.addView(rows, LinearLayout.LayoutParams(FILL, WRAP))
        for ((label, intent) in links) body.addView(ui.button(label) { a.launch(intent) }, LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(12) })
        return ui.scroll(body)
    }

    override fun shown() {
        if (loading) return
        loading = true
        a.work(cancel, load, { loading = false; show(emptyList()); rows.addView(ui.hint("No se ha podido comprobar: $it")) }) { loading = false; show(it) }
    }

    private fun show(list: List<Info>) {
        rows.removeAllViews()
        for (i in list) rows.addView(ui.info(i, when { i.intent != null -> { { a.launch(i.intent) } }; i.page != null -> { { a.open(i.page) } }; else -> null }),
            LinearLayout.LayoutParams(FILL, WRAP).apply { bottomMargin = ui.dp(8) })
    }
}

/** Qué permisos hay, para qué sirven y cómo están. Cada uno se da en la sección que lo necesita, que explica los pasos. */
class PermissionsPage(a: MainActivity) : InfoPage(a, "Permisos", "Ninguno es obligatorio: sin ellos solo deja de funcionar lo que se indica. Toca uno para ver los pasos. Para quitarlo, entra en los ajustes de Netto.",
    listOf("Abrir ajustes de Netto" to Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${a.packageName}"))), {
        fun row(name: String, on: Boolean, detail: String, page: String) = Info(name, if (on) "Concedido" else "Sin conceder", detail, page = page)
        listOf(
            row("Acceso a todos los archivos", a.device.canReadFiles(), "Mide y quita los archivos que elijas. Sin él no funcionan Limpieza, Archivos grandes, Duplicados, las carpetas de Almacenamiento ni Papelera.", "Limpieza"),
            row("Acceso a datos de uso", a.device.canReadUsage(), "Dice cuánto ocupa cada aplicación y cuándo la usaste. Sin él no funciona Aplicaciones, y Revisión no dice cuáles no usas.", "Aplicaciones"),
            row("Ubicación precisa", WifiScanner(a.applicationContext).permitted(), "Android la exige para ver las redes wifi cercanas, y debe estar encendida. Netto no lee tu posición. Sin ella no funciona Analizador wifi.", "Analizador wifi"))
    })

class ReviewPage(a: MainActivity) : InfoPage(a, "Revisión", "Solo mira, no cambia nada. Lo que necesita atención sale primero.", load = {
    val d = a.device
    val security = d.security()
    val alerts = security.count { it.warning }
    val battery = d.battery()
    val hot = battery.firstOrNull { it.warning }
    val net = d.network()[0]
    val rows = arrayListOf(d.storage(),
        Info("Seguridad", if (alerts == 0) "Sin avisos" else count(alerts, "aviso", "avisos"), security.filter { it.warning }.joinToString { it.name }, alerts > 0, "Seguridad"),
        Info("Batería", hot?.value ?: battery[0].value, hot?.detail ?: battery.getOrNull(1)?.value.orEmpty(), hot != null, "Batería"),
        Info("Red", net.value, net.detail, net.warning, "Red"))
    if (d.canReadFiles()) a.trash.list().let { t -> if (t.isNotEmpty()) rows += Info("Papelera de Netto", bytes(t.sum()), "Ese espacio se libera al vaciarla.", page = "Papelera") }
    if (d.canReadUsage()) {
        val old = System.currentTimeMillis() - 180 * Device.DAY
        val unused = d.apps(Cancel()).filter { !it.system && it.installed < old && it.lastUsed < old && it.pkg != a.packageName }
        rows += Info("Aplicaciones sin usar", if (unused.isEmpty()) "Ninguna" else "${unused.size}", if (unused.isEmpty()) "" else "Android no ha registrado que las abrieras en 6 meses.", page = "Aplicaciones")
    } else rows += Info("Aplicaciones sin usar", "Falta permiso", "Netto necesita permiso para ver cuándo usaste cada una.", page = "Aplicaciones")
    rows.sortedByDescending { it.warning }
})

private fun List<Trashed>.sum() = sumOf { it.size }

class UpdatesPage(a: MainActivity) : Page(a, "Actualizaciones") {
    override fun build(): View {
        val state = ui.hint("Consultando GitHub…")
        val get = ui.button("Ver en GitHub", true) { }.apply { visibility = View.GONE }
        val body = ui.column(
            ui.hint("Android no deja que otra aplicación instale estas actualizaciones. Netto te lleva a donde se hacen."),
            ui.card(ui.column(ui.text("Android", 17f, bold = true), ui.hint("Versión ${android.os.Build.VERSION.RELEASE}, parche ${android.os.Build.VERSION.SECURITY_PATCH}."), ui.button("Buscar actualización") { a.launch(a.device.systemUpdate()) }, gap = 8)),
            ui.card(ui.column(ui.text("Aplicaciones", 17f, bold = true), ui.hint("En Google Play, toca tu foto y después Gestionar aplicaciones y dispositivo."),
                ui.button("Abrir Google Play") { a.packageManager.getLaunchIntentForPackage("com.android.vending")?.let(a::launch) ?: a.toast("Este equipo no tiene Google Play.") }, gap = 8)),
            ui.card(ui.column(ui.text("Netto ${version(a)}", 17f, bold = true), state, get, gap = 8)), gap = 12)
        a.work(cancel, { Releases.latest() }, { state.text = "No se ha podido consultar: $it" }) { r ->
            if (r == null) state.text = "Todavía no hay versiones de Android publicadas."
            else if (Releases.compare(r.version, version(a)) <= 0) state.text = "Tienes la última versión."
            else {
                state.text = "Hay una versión nueva: ${r.version}\n\n${r.notes.substringBefore("\n## ").trim()}"
                get.visibility = View.VISIBLE
                get.setOnClickListener { a.launch(Intent(Intent.ACTION_VIEW, Uri.parse(r.page))) }
            }
        }
        return ui.scroll(body)
    }
}

class HistoryPage(a: MainActivity) : Page(a, "Historial") {
    private lateinit var status: TextView
    private lateinit var clear: View
    private lateinit var lines: Ui.Lines

    override fun build(): View {
        status = ui.hint("")
        clear = ui.button("Borrar historial") {
            a.confirm("¿Borrar el historial?", "No deshace los cambios anotados, solo borra la lista.", "Borrar") { a.history.clear(); shown() }
        }
        lines = ui.Lines(false, {}, {})
        return listPage(this, ui.hint("Lo que Netto ha cambiado en este equipo. No sale de él."), status, lines, clear)
    }

    override fun shown() {
        val all = a.history.read()
        lines.show(all.mapIndexed { i, (date, text) -> Line(i, text, date) })
        status.text = if (all.isEmpty()) "Aún no hay nada anotado." else count(all.size, "anotación.", "anotaciones.")
        ui.enable(clear, all.isNotEmpty())
    }
}

/** Texto y botones arriba, lista en medio y acción principal abajo, siempre a la vista. */
fun listPage(p: Page, top: View, status: View, lines: Ui.Lines, bottom: View): View = LinearLayout(p.a).apply {
    val ui = p.ui
    orientation = LinearLayout.VERTICAL
    addView(ui.column(top, status, gap = 8).apply { setPadding(ui.dp(16), 0, ui.dp(16), ui.dp(8)) }, LinearLayout.LayoutParams(FILL, WRAP))
    addView(ui.list(lines), LinearLayout.LayoutParams(FILL, 0, 1f))
    addView(ui.column(bottom).apply { setPadding(ui.dp(16), ui.dp(8), ui.dp(16), ui.dp(12)) }, LinearLayout.LayoutParams(FILL, WRAP))
}
