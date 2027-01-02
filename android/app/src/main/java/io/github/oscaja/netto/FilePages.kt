// Secciones que leen o quitan archivos y aplicaciones.
package io.github.oscaja.netto

import android.Manifest
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.storage.StorageManager
import android.provider.Settings
import android.view.View
import android.widget.CheckBox
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import java.io.File
import java.time.Instant
import java.time.ZoneId

/** Android frena algunos permisos en las aplicaciones que no vienen de una tienda. */
const val RESTRICTED = "Si Android dice que es un ajuste restringido, abre Ajustes, Aplicaciones, Netto, toca el menú de tres puntos, elige «Permitir ajustes restringidos» y repite los pasos."

/** Página que necesita un permiso: lo explica, y al volver de los Ajustes sigue sola. */
abstract class GatedPage(a: MainActivity, title: String) : Page(a, title) {
    private lateinit var frame: FrameLayout
    private var ready = false
    protected abstract fun main(): View
    protected open fun allowed() = a.device.canReadFiles()
    protected open fun started() {}

    protected open fun gate(): View = ask("Netto necesita acceso a tus archivos",
        "Sirve para medir lo que ocupan y quitar los que elijas. Netto no envía tus archivos a ningún sitio y siempre pregunta antes de borrar.\n\nAndroid no deja ver los datos internos de otras aplicaciones, tampoco con este permiso.\n\n" + if (Build.VERSION.SDK_INT >= 30) "Al pulsar se abre un ajuste de Android: activa «Permitir acceso para gestionar todos los archivos» y vuelve a Netto con Atrás." else "Al pulsar, elige Permitir en el aviso de Android.") {
        if (Build.VERSION.SDK_INT >= 30) a.launch(Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:${a.packageName}")))
        else a.requestPermissions(arrayOf(Manifest.permission.WRITE_EXTERNAL_STORAGE, Manifest.permission.READ_EXTERNAL_STORAGE), 1)
    }

    protected fun ask(title: String, text: String, click: () -> Unit) =
        ui.scroll(ui.card(ui.column(ui.text(title, 17f, bold = true), ui.hint(text), ui.button("Dar permiso", true, click), gap = 12)).let { ui.column(it) })

    override fun build(): View { frame = FrameLayout(a); return frame }

    override fun shown() {
        if (ready && allowed()) { again(); return }
        ready = allowed()
        frame.removeAllViews()
        frame.addView(if (ready) main() else gate())
        if (ready) started()
    }

    /** Al volver a una página que ya estaba lista. */
    protected open fun again() {}

    protected fun failed(status: TextView): (String) -> Unit = { status.text = "No se ha podido terminar: $it" }

    protected fun where(file: File): String {
        val root = a.device.roots().firstOrNull { file.path.startsWith(it.path) } ?: return file.parent ?: ""
        return file.parent.orEmpty().removePrefix(root.path).trim('/').ifEmpty { a.device.rootName(root) }
    }

    protected fun day(time: Long) = date(Instant.ofEpochMilli(time).atZone(ZoneId.systemDefault()).toLocalDate())

    protected fun result(r: DeleteResult, one: String, many: String = one) = count(r.done.size, "archivo $one", "archivos $many") + ", ${bytes(r.bytes)}." +
        if (r.failed > 0) " ${count(r.failed, "se ha dejado", "se han dejado")} porque ha cambiado o Android no lo permite." else ""

    protected fun toTrash(items: () -> List<Item>, asked: Int, status: TextView, done: () -> Unit) {
        status.text = "Moviendo a la papelera…"
        val trash = a.trash
        a.work(cancel, {
            val list = items()
            val r = trash.move(list)
            if (r.done.isNotEmpty()) a.history.add("$title: ${result(r, "a la papelera de Netto")}")
            rescan(r.done.map { it.file })
            DeleteResult(r.done, asked - r.done.size)
        }, failed(status)) { done(); status.text = result(it, "en la papelera de Netto") + " El espacio se libera al vaciarla." }
    }
}

/** Avisa a la galería de que unos archivos ya no están, o han vuelto. */
fun Page.rescan(files: List<File>) { if (files.isNotEmpty()) android.media.MediaScannerConnection.scanFile(a.applicationContext, files.map { it.path }.toTypedArray(), null, null) }

class CleanPage(a: MainActivity) : GatedPage(a, "Limpieza") {
    private lateinit var status: TextView
    private lateinit var rows: LinearLayout
    private lateinit var clean: TextView
    private var found = emptyList<Category>()
    private val chosen = HashSet<Category>()

    override fun main(): View {
        status = ui.hint("Analizando…")
        rows = ui.column()
        clean = ui.button("Limpiar", true, ::ask)
        val body = ui.column(ui.hint("Analizar no modifica nada. Aquí se borra definitivamente, sin pasar por la papelera."), status, rows, clean, gap = 10)
        if (Build.VERSION.SDK_INT >= 30) body.addView(ui.card(ui.column(ui.text("Caché de las aplicaciones", 16f, bold = true),
            ui.hint("Android no deja que Netto la vacíe por su cuenta. Este botón abre su propio aviso, que borra la caché que las aplicaciones guardan fuera de su zona interna."),
            ui.button("Abrir el aviso de Android") { a.launch(Intent(StorageManager.ACTION_CLEAR_APP_CACHE)) }, gap = 10)), LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(20) })
        return ui.scroll(body)
    }

    override fun started() = analyze(null)

    private fun analyze(after: String?) {
        ui.enable(clean, false)
        val roots = a.device.roots()
        a.work(cancel, { Cleaner.analyze(roots, System.currentTimeMillis(), cancel) }, failed(status)) { all ->
            found = all
            chosen.clear(); chosen += all.filter { it.selected && it.items.isNotEmpty() }
            rows.removeAllViews()
            for (c in all) rows.addView(row(c), LinearLayout.LayoutParams(FILL, WRAP).apply { bottomMargin = ui.dp(8) })
            update(after)
        }
    }

    private fun row(c: Category): View {
        val box = CheckBox(a).apply {
            text = c.name; textSize = 15f; setTextColor(ui.color(R.color.ink)); minHeight = ui.dp(48); buttonTintList = android.content.res.ColorStateList.valueOf(ui.color(R.color.primary))
            isChecked = c in chosen; isEnabled = c.items.isNotEmpty()
            setOnCheckedChangeListener { _, on -> if (on) chosen += c else chosen -= c; update(null) }
        }
        val content = ui.column(ui.row(box, ui.text(if (c.items.isEmpty()) "Nada" else bytes(c.size), 15f, bold = true)), ui.hint(c.detail), gap = 2)
        if (c.items.isNotEmpty()) content.addView(ui.text("Ver ${count(c.items.size, "archivo", "archivos")}", 14f, R.color.primary, true).apply {
            minHeight = ui.dp(48); gravity = android.view.Gravity.CENTER_VERTICAL; setOnClickListener { a.push(FilesPage(a, c)) }
        })
        return ui.card(content)
    }

    private fun update(after: String?) {
        val total = chosen.sumOf { it.size }
        status.text = after ?: if (found.all { it.items.isEmpty() }) "No hay nada que limpiar." else "Seleccionado: ${bytes(total)}."
        ui.enable(clean, chosen.isNotEmpty())
    }

    private fun ask() {
        val items = chosen.flatMap { it.items }
        a.confirm("¿Borrar ${count(items.size, "archivo", "archivos")}?", "Se liberarán hasta ${bytes(items.sumOf { it.size })}. No se podrán recuperar.\n\n" + chosen.joinToString("\n") { "• ${it.name}: ${bytes(it.size)}" }, "Borrar") {
            status.text = "Limpiando…"
            ui.enable(clean, false)
            a.work(cancel, { Storage.delete(items).also { if (it.done.isNotEmpty()) a.history.add("Limpieza: ${result(it, "borrado", "borrados")}") } }, failed(status)) { analyze(result(it, "borrado", "borrados")) }
        }
    }
}

/** Los archivos de una categoría de limpieza, para verlos antes de borrar. */
class FilesPage(a: MainActivity, private val c: Category) : Page(a, c.name) {
    override fun build(): View {
        val lines = ui.Lines(false, {}) { a.openFile((it.item as Item).file) }
        lines.show(c.items.map { Line(it, it.file.name, it.file.parent.orEmpty(), bytes(it.size), picture = Pictures.file(it.file)) })
        return listPage(this, ui.hint("Toca un archivo para abrirlo."), ui.text("${count(c.items.size, "archivo", "archivos")}, ${bytes(c.size)}", bold = true), lines, View(a))
    }
}

/** Archivos de más de 100 MB o, con kind, todos los de un tipo. */
class LargePage(a: MainActivity, private val kind: Kind? = null) : GatedPage(a, kind?.label ?: "Archivos grandes") {
    private lateinit var status: TextView
    private lateinit var lines: Ui.Lines
    private lateinit var remove: TextView
    private var items = emptyList<Item>()

    override fun main(): View {
        status = ui.hint("Buscando…")
        remove = ui.button("Mover a la papelera", true, ::ask)
        lines = ui.Lines(true, { ui.enable(remove, lines.chosen.isNotEmpty()); if (lines.chosen.isNotEmpty()) status.text = "Seleccionado: ${bytes(lines.chosen.sumOf { (it as Item).size })}." }) { a.openFile((it.item as Item).file) }
        ui.enable(remove, false)
        return listPage(this, ui.hint(if (kind == null) "Archivos de más de 100 MB. Toca uno para abrirlo antes de decidir." else "De mayor a menor. Toca uno para abrirlo antes de decidir. Los de Android/media son de aplicaciones como WhatsApp y pueden dejar de verse en ellas."), status, lines, remove)
    }

    override fun started() {
        val roots = a.device.roots()
        a.work(cancel, { if (kind == null) Storage.large(roots, 100_000_000, cancel) else Storage.ofKind(roots, kind, cancel) }, failed(status)) { items = it; show() }
    }

    private fun show() {
        lines.show(items.map { Line(it, it.file.name, "${where(it.file)} · ${day(it.modified)}", bytes(it.size), picture = Pictures.file(it.file)) })
        status.text = if (items.isEmpty()) (if (kind == null) "No hay archivos de más de 100 MB." else "No hay ninguno.") else "${count(items.size, "archivo", "archivos")}, ${bytes(items.sumOf { it.size })}."
    }

    private fun ask() {
        val chosen = items.filter { it in lines.chosen }
        a.confirm("¿Mover a la papelera?", chosen.take(8).joinToString("\n") { "• ${it.file.name}" } + (if (chosen.size > 8) "\n• y ${chosen.size - 8} más" else "") + "\n\nPodrás recuperarlos en Papelera.", "Mover") {
            ui.enable(remove, false)
            toTrash({ chosen }, chosen.size, status) { items = items.filter { it.file.exists() }; lines.chosen.clear(); show() }
        }
    }
}

class DuplicatesPage(a: MainActivity) : GatedPage(a, "Duplicados") {
    private lateinit var status: TextView
    private lateinit var lines: Ui.Lines
    private lateinit var remove: TextView
    private lateinit var pick: TextView
    private var groups = emptyList<List<Item>>()

    override fun main(): View {
        status = ui.hint("Buscando archivos del mismo tamaño…")
        remove = ui.button("Mover a la papelera", true, ::ask)
        pick = ui.button("Elegir las copias más nuevas") { groups.forEach { lines.chosen.remove(it[0]); lines.chosen.addAll(it.drop(1)) }; show(); selected() }
        lines = ui.Lines(true, ::selected) { a.openFile((it.item as Item).file) }
        ui.enable(remove, false); ui.enable(pick, false)
        return listPage(this, ui.hint("Contenido idéntico, de 100 kB o más. Netto conserva siempre al menos una copia. Los archivos de Android/media son de aplicaciones como WhatsApp y pueden dejar de verse en ellas."),
            status, lines, ui.column(pick, remove, gap = 8))
    }

    override fun started() {
        val roots = a.device.roots()
        a.work(cancel, { Storage.duplicates(roots, 100_000, cancel) { i, n -> a.runOnUiThread { if (!cancel.cancelled) status.text = "Comparando contenido: $i de $n…" } } }, failed(status)) { groups = it; show(); ui.enable(pick, it.isNotEmpty()) }
    }

    private fun selected() {
        // Si se marcan todas las copias de un grupo, no se puede seguir.
        val whole = groups.any { g -> g.all { it in lines.chosen } }
        ui.enable(remove, lines.chosen.isNotEmpty() && !whole)
        if (whole) status.text = "Deja al menos una copia sin marcar en cada grupo."
        else if (lines.chosen.isNotEmpty()) status.text = "Seleccionado: ${bytes(lines.chosen.sumOf { (it as Item).size })}."
    }

    private fun show() {
        lines.show(groups.flatMapIndexed { n, g -> listOf(Line("grupo ${g[0].file.path}", "Grupo ${n + 1}: ${g.size} copias", "${bytes(g[0].size)} cada una", checkable = false, header = true)) +
            g.map { Line(it, it.file.name, "${where(it.file)} · ${day(it.modified)}", picture = Pictures.file(it.file)) } })
        status.text = if (groups.isEmpty()) "No hay duplicados." else "${count(groups.size, "grupo", "grupos")}. Se pueden liberar ${bytes(groups.sumOf { it[0].size * (it.size - 1) })}."
    }

    private fun ask() {
        val chosen = lines.chosen.filterIsInstance<Item>().toSet()
        val all = groups
        a.confirm("¿Mover ${count(chosen.size, "copia", "copias")} a la papelera?", "Netto vuelve a comprobar que queda otra copia idéntica de cada archivo. Podrás recuperarlos en Papelera.", "Mover") {
            ui.enable(remove, false); ui.enable(pick, false)
            toTrash({ Storage.keepOne(all, chosen, cancel) }, chosen.size, status) {
                groups = groups.map { g -> g.filter { it.file.exists() } }.filter { it.size > 1 }
                lines.chosen.clear(); show(); ui.enable(pick, groups.isNotEmpty())
            }
        }
    }
}

class MapPage(a: MainActivity) : GatedPage(a, "Almacenamiento") {
    private lateinit var body: LinearLayout
    private lateinit var top: LinearLayout
    private lateinit var path: TextView
    private var dir: File? = null
    private var root: File? = null
    private var job = Cancel()

    override fun main(): View {
        top = ui.column()
        summary()
        path = ui.text("", 16f, bold = true)
        body = ui.column()
        return ui.scroll(ui.column(ui.card(top), path, body, gap = 12))
    }

    override fun again() = summary()

    /** Qué llena el móvil. Cada tipo lleva a donde se puede quitar. */
    private fun summary() {
        val total = a.device.total(); val free = a.device.free()
        a.work(cancel, { a.device.shares() }, { }) { s ->
            top.removeAllViews()
            fun add(v: View, gap: Int = 0) = top.addView(v, LinearLayout.LayoutParams(FILL, WRAP).apply { topMargin = ui.dp(gap) })
            add(ui.text("${bytes(free)} libres de ${bytes(total)}", 19f, bold = true))
            if (s == null) {
                add(ui.bar(1 - free.toDouble() / total), 10)
                add(ui.hint("Con el permiso de datos de uso, aquí verás cuánto ocupan tus aplicaciones, fotos y vídeos."), 8)
                add(ui.button("Ver qué ocupa más") { a.open("Aplicaciones") }, 10)
            } else {
                add(SplitBar(ui, listOf(s.apps to R.color.type1, s.photos to R.color.type2, s.videos to R.color.type3, s.audio to R.color.type4, s.others to R.color.type5, s.system to R.color.type6, s.free to R.color.line)), 12)
                for ((name, size, color) in listOf(Triple("Aplicaciones", s.apps, R.color.type1), Triple("Fotos", s.photos, R.color.type2), Triple("Vídeos", s.videos, R.color.type3), Triple("Audio", s.audio, R.color.type4)))
                    add(ui.link(name, bytes(size), R.color.ink, { a.open(name) }, color), if (name == "Aplicaciones") 6 else 0)
                for ((name, size, color) in listOf(Triple("Otros archivos", s.others, R.color.type5), Triple("Android y lo que no detalla", s.system, R.color.type6)))
                    add(LinearLayout(a).apply {
                        gravity = android.view.Gravity.CENTER_VERTICAL; minimumHeight = ui.dp(44)
                        addView(View(a).apply { background = ui.shape(color, 4) }, LinearLayout.LayoutParams(ui.dp(12), ui.dp(12)).apply { marginEnd = ui.dp(10) })
                        addView(ui.text(name, 15f), LinearLayout.LayoutParams(0, WRAP, 1f)); addView(ui.text(bytes(size), 15f, bold = true), LinearLayout.LayoutParams(WRAP, WRAP).apply { marginEnd = ui.dp(26) })
                    })
                add(ui.hint("Toca un tipo para ver sus archivos y quitar lo que sobra. Abajo están tus carpetas."), 6)
            }
        }
    }

    override fun started() = a.device.roots().let { if (it.size == 1) open(it[0], it[0]) else chooseRoot() }

    private fun chooseRoot() {
        dir = null; root = null
        path.text = "Unidades"
        body.removeAllViews()
        for (r in a.device.roots()) add(ui.card(ui.text(a.device.rootName(r), 16f)) { open(r, r) })
    }

    private fun add(v: View) = body.addView(v, LinearLayout.LayoutParams(FILL, WRAP).apply { bottomMargin = ui.dp(8) })

    private fun open(folder: File, inside: File) {
        job.cancel(); job = Cancel()
        val mine = job
        dir = folder; root = inside
        path.text = if (folder == inside) a.device.rootName(inside) else folder.path.removePrefix(inside.path + "/")
        body.removeAllViews()
        body.addView(ui.hint("Midiendo…"))
        a.work(mine, { Storage.sizes(folder, inside, mine) }, { body.removeAllViews(); body.addView(ui.hint("No se ha podido leer: $it")) }) { list ->
            body.removeAllViews()
            val top = maxOf(1L, list.firstOrNull()?.size ?: 1)
            for (e in list.take(200)) add(ui.card(ui.column(ui.row(ui.text(e.file.name, 15f, bold = e.folder), ui.text(bytes(e.size), 15f, bold = true)), ui.bar(e.size.toDouble() / top),
                ui.hint(if (e.folder) count(e.files, "archivo", "archivos") else "Archivo"), gap = 5)) { if (e.folder) open(e.file, inside) else a.openFile(e.file) })
            if (list.isEmpty()) body.addView(ui.hint("Carpeta vacía."))
            if (list.size > 200) body.addView(ui.hint("Y ${list.size - 200} elementos más pequeños."))
        }
    }

    override fun back(): Boolean {
        val folder = dir; val inside = root
        if (folder == null || inside == null) return false
        if (folder != inside) { open(folder.parentFile!!, inside); return true }
        job.cancel()
        if (a.device.roots().size > 1) { chooseRoot(); return true }
        return false
    }
}

/** Las que necesitan saber cuánto se usa cada aplicación. */
abstract class UsagePage(a: MainActivity, title: String) : GatedPage(a, title) {
    override fun allowed() = a.device.canReadUsage()
    override fun gate() = ask("Netto necesita ver el uso de las aplicaciones",
        "Android solo dice cuánto ocupa cada aplicación y cuándo la usaste con el permiso «Acceso a datos de uso». Netto no guarda ni envía esos datos.\n\n1. Al pulsar se abre una lista: busca Netto y tócalo.\n2. Activa «Permitir acceso a datos de uso».\n3. Vuelve a Netto con Atrás.\n\n" + RESTRICTED) { a.launch(Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS)) }
}

/** Aplicaciones que trabajan sin estar abiertas. Limitarlas se hace en los ajustes de Android. */
class BusyPage(a: MainActivity) : UsagePage(a, "Segundo plano") {
    private lateinit var status: TextView
    private lateinit var lines: Ui.Lines

    override fun main(): View {
        status = ui.hint("Comprobando…")
        lines = ui.Lines(false, {}) { choose(it.item as App) }
        return listPage(this, ui.hint("Aplicaciones que instalaste y que han trabajado más de una hora sin estar en pantalla en los últimos 7 días, o que pueden gastar batería sin límite. Es normal en las de música, mapas, relojes o VPN. Toca una para limitarla."), status, lines, ui.button("Ver el uso de la batería") { a.launch(Intent(Intent.ACTION_POWER_USAGE_SUMMARY)) })
    }

    override fun started() = a.work(cancel, { a.device.apps(cancel).busy(a.packageName) }, failed(status)) { list ->
        lines.show(list.map { app ->
            val used = if (app.lastUsed > 0) "Último uso: ${day(app.lastUsed)}" else "Sin uso registrado en un año"
            Line(app, app.name, used + if (app.unlimited) " · Batería sin límite" else "", if (app.hidden >= 60_000) (app.hidden / 60_000).let { if (it < 60) "$it min" else "${it / 60} h" } else "", picture = Pictures.app(app.pkg))
        })
        status.text = if (list.isEmpty()) "Ninguna destaca: no hay nada que limitar." else count(list.size, "aplicación.", "aplicaciones.") + if (Build.VERSION.SDK_INT < 29) " Las horas solo se saben desde Android 10." else ""
    }
    override fun again() = started()

    private fun choose(app: App) {
        android.app.AlertDialog.Builder(a).setTitle(app.name)
            .setMessage("Para que gaste menos, entra en sus ajustes, toca Batería y elige «Optimizada», o «Restringida» si no necesitas que trabaje sola.\n\nRestringida puede retrasar sus avisos. No lo hagas con mensajería, alarmas, relojes o aplicaciones de salud.")
            .setNegativeButton("Cerrar", null)
            .setPositiveButton("Abrir sus ajustes") { _, _ -> a.launch(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${app.pkg}"))) }.show()
    }
}

class AppsPage(a: MainActivity) : UsagePage(a, "Aplicaciones") {
    private lateinit var status: TextView
    private lateinit var lines: Ui.Lines
    private lateinit var sort: TextView
    private var apps = emptyList<App>()
    private var byUse = false
    private var system = false

    override fun main(): View {
        status = ui.hint("Midiendo…")
        lines = ui.Lines(false, {}) { choose(it.item as App) }
        sort = ui.button("Ordenar por último uso") { byUse = !byUse; sort.text = if (byUse) "Ordenar por tamaño" else "Ordenar por último uso"; show() }
        val all = CheckBox(a).apply { text = "Mostrar también las de Android"; textSize = 14f; minHeight = ui.dp(48); setTextColor(ui.color(R.color.ink)); setOnCheckedChangeListener { _, on -> system = on; show() } }
        return listPage(this, ui.column(ui.hint("Toca una aplicación para desinstalarla o ver sus ajustes."), all), status, lines, sort)
    }

    override fun started() = a.work(cancel, { a.device.apps(cancel) }, failed(status)) { apps = it; show() }
    override fun again() = started() // puede haberse desinstalado alguna

    private fun show() {
        val list = apps.filter { system || !it.system }.sortedWith(if (byUse) compareBy { it.lastUsed } else compareByDescending { it.size })
        lines.show(list.map { app ->
            val used = if (app.lastUsed > 0) "Último uso: ${day(app.lastUsed)}" else "Sin uso registrado en un año"
            Line(app, app.name, used + (if (app.cache > 1_000_000) " · Caché: ${bytes(app.cache)}" else "") + if (app.enabled) "" else " · Desactivada", if (app.size < 0) "–" else bytes(app.size), picture = Pictures.app(app.pkg))
        })
        status.text = "${count(list.size, "aplicación", "aplicaciones")}, ${bytes(list.sumOf { maxOf(0, it.size) })}."
    }

    private fun choose(app: App) {
        val settings = Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:${app.pkg}"))
        val b = android.app.AlertDialog.Builder(a).setTitle(app.name).setNegativeButton("Cerrar", null).setNeutralButton("Ver ajustes") { _, _ -> a.launch(settings) }
        if (app.system) b.setMessage("Viene con Android. En sus ajustes puedes desactivarla, si el fabricante lo permite, o vaciar su caché.")
        else b.setMessage("En sus ajustes puedes vaciar su caché o forzar su cierre. Si la desinstalas, Android te pedirá confirmación y se borrarán sus datos.")
            .setPositiveButton("Desinstalar") { _, _ -> a.launch(Intent(Intent.ACTION_DELETE, Uri.parse("package:${app.pkg}"))) }
        b.show()
    }
}

class TrashPage(a: MainActivity) : GatedPage(a, "Papelera") {
    private lateinit var status: TextView
    private lateinit var lines: Ui.Lines
    private lateinit var restore: TextView
    private lateinit var delete: TextView

    override fun main(): View {
        status = ui.hint("")
        restore = ui.button("Recuperar", false) {
            val chosen = lines.chosen.map { it as Trashed }; val trash = a.trash
            a.work(cancel, { val back = chosen.mapNotNull { trash.restore(it) }; rescan(back); val ok = back.size; if (ok > 0) a.history.add("Papelera: ${count(ok, "archivo recuperado", "archivos recuperados")}."); ok }, failed(status)) {
                load(); status.text = count(it, "archivo recuperado.", "archivos recuperados.") + if (it < chosen.size) " No se han podido recuperar ${chosen.size - it}." else ""
            }
        }
        delete = ui.button("Borrar del todo", true) {
            val chosen = lines.chosen.map { it as Trashed }; val trash = a.trash
            a.confirm("¿Borrar ${count(chosen.size, "archivo", "archivos")} del todo?", "Se liberarán ${bytes(chosen.sumOf { it.size })}. No se podrán recuperar.", "Borrar") {
                a.work(cancel, { val ok = trash.delete(chosen); if (ok > 0) a.history.add("Papelera: ${count(ok, "archivo borrado", "archivos borrados")} del todo."); ok }, failed(status)) {
                    load(); status.text = count(it, "archivo borrado.", "archivos borrados.")
                }
            }
        }
        lines = ui.Lines(true, { val on = lines.chosen.isNotEmpty(); ui.enable(restore, on); ui.enable(delete, on) }) { }
        val all = ui.button("Marcar todo") { lines.chosen.addAll(lines.lines.map { it.item }); lines.show(lines.lines) }
        return listPage(this, ui.hint("Lo que has quitado desde Archivos grandes y Duplicados. Sigue ocupando espacio hasta que lo borras del todo; Netto no lo borra solo."), status, lines, ui.column(all, restore, delete, gap = 8))
    }

    override fun started() = load()
    override fun again() = load()

    private fun load() {
        val items = a.trash.list()
        lines.chosen.clear()
        lines.show(items.map { Line(it, it.origin.name, "${where(it.origin)} · ${day(it.date)}", bytes(it.size), picture = Pictures.file(it.file, it.origin.name)) })
        status.text = if (items.isEmpty()) "La papelera está vacía." else "${count(items.size, "archivo", "archivos")}, ${bytes(items.sumOf { it.size })}."
    }
}
