// Lectura del almacenamiento: limpieza, archivos grandes, duplicados y mapa. Sin nada de Android, para poder probarlo.
package io.github.oscaja.netto

import java.io.File
import java.io.FileInputStream
import java.io.IOException
import java.nio.file.Files
import java.security.MessageDigest
import java.util.concurrent.CancellationException
import java.util.concurrent.atomic.AtomicBoolean

/** Permite detener un trabajo largo desde la pantalla. */
class Cancel {
    private val flag = AtomicBoolean()
    fun cancel() = flag.set(true)
    val cancelled get() = flag.get()
    fun check() { if (flag.get()) throw CancellationException() }
}

/** Un archivo tal como estaba al analizar. Si después cambia, ya no se toca. */
data class Item(val file: File, val size: Long, val modified: Long) {
    constructor(file: File) : this(file, file.length(), file.lastModified())

    fun unchanged() = file.isFile && !Files.isSymbolicLink(file.toPath()) && file.length() == size && file.lastModified() == modified
}

class DeleteResult(val done: List<Item>, val failed: Int) { val bytes = done.sumOf { it.size } }

/** Tipos que se distinguen por la extensión. */
enum class Kind(val label: String, val extensions: Set<String>) {
    PHOTO("Fotos", setOf("jpg", "jpeg", "png", "webp", "heic", "heif", "gif", "bmp", "dng", "avif")),
    VIDEO("Vídeos", setOf("mp4", "mkv", "mov", "3gp", "webm", "avi", "m4v", "ts", "mpg", "mpeg")),
    AUDIO("Audio", setOf("mp3", "m4a", "aac", "ogg", "opus", "flac", "wav", "amr", "wma"));

    fun matches(file: File) = file.extension.lowercase() in extensions
}

/** Cuánto ocupa cada tipo. system es lo que Android no atribuye a nada más. */
class Shares(val apps: Long, val photos: Long, val videos: Long, val audio: Long, val others: Long, val system: Long, val free: Long)

object Storage {
    /** files incluye fotos, vídeos, audio y lo demás. Android cuenta dos veces algunos archivos de las aplicaciones: las cifras se ajustan para no pasar de lo ocupado. */
    fun shares(total: Long, free: Long, apps: Long, photos: Long, videos: Long, audio: Long, files: Long): Shares {
        val used = maxOf(0, total - free)
        val others = maxOf(0, files - photos - videos - audio)
        val own = minOf(apps, maxOf(0, used - photos - videos - audio - others))
        return Shares(own, photos, videos, audio, others, maxOf(0, used - own - photos - videos - audio - others), free)
    }

    /** Todos los archivos de un tipo, de mayor a menor. Lo oculto no: suelen ser copias que hacen las aplicaciones. */
    fun ofKind(roots: List<File>, kind: Kind, cancel: Cancel): List<Item> {
        val found = ArrayList<Item>()
        for (root in roots) walk(root, cancel, { !it.name.startsWith(".") && !isTrash(it, root) }) { if (kind.matches(it) && !it.name.startsWith(".")) found.add(Item(it)) }
        return found.sortedByDescending { it.size }
    }

    const val TRASH = "Netto/Papelera"

    /** Android no deja leer estas dos carpetas a ninguna aplicación: se omiten para no dar errores ni cifras a medias. */
    fun blocked(dir: File, root: File) = dir.path == "${root.path}/Android/data" || dir.path == "${root.path}/Android/obb"

    /** Recorre los archivos sin seguir enlaces. enter decide en qué carpetas se entra. */
    fun walk(root: File, cancel: Cancel, enter: (File) -> Boolean = { true }, visit: (File) -> Unit) {
        val pending = ArrayDeque(listOf(root))
        while (pending.isNotEmpty()) {
            cancel.check()
            for (file in pending.removeLast().listFiles() ?: continue) {
                if (Files.isSymbolicLink(file.toPath())) continue
                if (file.isDirectory) { if (!blocked(file, root) && enter(file)) pending.add(file) }
                else if (file.isFile) visit(file)
            }
        }
    }

    private fun isTrash(dir: File, root: File) = dir.path == "${root.path}/$TRASH"

    fun large(roots: List<File>, min: Long, cancel: Cancel): List<Item> {
        val found = ArrayList<Item>()
        for (root in roots) walk(root, cancel, { !isTrash(it, root) }) { if (it.length() >= min && !it.name.startsWith(".")) found.add(Item(it)) }
        return found.sortedByDescending { it.size }
    }

    /** Grupos de archivos con el mismo contenido, comprobado entero. El primero de cada grupo es el más antiguo. */
    fun duplicates(roots: List<File>, min: Long, cancel: Cancel, progress: (Int, Int) -> Unit = { _, _ -> }): List<List<Item>> {
        val bySize = HashMap<Long, MutableList<Item>>()
        // Lo oculto y las copias de seguridad de las aplicaciones no se tocan: suelen necesitar todos sus archivos.
        for (root in roots) walk(root, cancel, { !it.name.startsWith(".") && it.name !in setOf("Backups", "Databases") && !isTrash(it, root) }) {
            if (it.length() >= min && !it.name.startsWith(".")) Item(it).let { item -> bySize.getOrPut(item.size) { ArrayList() }.add(item) }
        }
        val candidates = bySize.values.filter { it.size > 1 }
        val groups = ArrayList<List<Item>>()
        candidates.forEachIndexed { index, same ->
            progress(index, candidates.size)
            for (start in same.groupBy { hash(it.file, 65536, cancel) }.filterKeys { it != null }.values.filter { it.size > 1 })
                groups += start.groupBy { hash(it.file, Long.MAX_VALUE, cancel) }.filterKeys { it != null }.values.filter { it.size > 1 }
        }
        return groups.map { g -> g.sortedWith(compareBy({ it.modified }, { it.file.path })) }.sortedByDescending { it[0].size * (it.size - 1) }
    }

    /** null si no se puede leer. */
    fun hash(file: File, limit: Long, cancel: Cancel): String? = try {
        val digest = MessageDigest.getInstance("SHA-256")
        val buffer = ByteArray(65536)
        var left = limit
        FileInputStream(file).use {
            while (left > 0) {
                cancel.check()
                val read = it.read(buffer, 0, minOf(left, buffer.size.toLong()).toInt())
                if (read < 0) break
                digest.update(buffer, 0, read)
                left -= read
            }
        }
        digest.digest().joinToString("") { "%02x".format(it) }
    } catch (_: IOException) { null }

    /** De los elegidos, los que se pueden quitar sin que desaparezca la última copia de ningún grupo. */
    fun keepOne(groups: List<List<Item>>, chosen: Set<Item>, cancel: Cancel): List<Item> {
        val safe = ArrayList<Item>()
        for (group in groups) {
            val remove = group.filter { it in chosen }
            if (remove.isEmpty()) continue
            // Se vuelve a leer una copia de las que se quedan: podría haber cambiado desde el análisis.
            val kept = group.filter { it !in chosen && it.unchanged() }.firstNotNullOfOrNull { hash(it.file, Long.MAX_VALUE, cancel) } ?: continue
            remove.filterTo(safe) { it.unchanged() && hash(it.file, Long.MAX_VALUE, cancel) == kept }
        }
        return safe
    }

    /** Borra definitivamente solo lo que sigue igual que al analizar. */
    fun delete(items: List<Item>): DeleteResult {
        val done = items.filter { it.unchanged() && it.file.delete() }
        return DeleteResult(done, items.size - done.size)
    }

    /** Lo que ocupa cada elemento de una carpeta, de mayor a menor. */
    fun sizes(dir: File, root: File, cancel: Cancel): List<Entry> = (dir.listFiles() ?: emptyArray())
        .filter { !Files.isSymbolicLink(it.toPath()) && !blocked(it, root) }
        .map { file ->
            cancel.check()
            if (!file.isDirectory) return@map Entry(file, false, file.length(), 1)
            var size = 0L; var count = 0
            // La raíz se mantiene para seguir saltando las carpetas que Android no deja leer.
            val pending = ArrayDeque(listOf(file))
            while (pending.isNotEmpty()) {
                cancel.check()
                for (f in pending.removeLast().listFiles() ?: continue) {
                    if (Files.isSymbolicLink(f.toPath())) continue
                    if (f.isDirectory) { if (!blocked(f, root)) pending.add(f) } else { size += f.length(); count++ }
                }
            }
            Entry(file, true, size, count)
        }.sortedByDescending { it.size }
}

class Entry(val file: File, val folder: Boolean, val size: Long, val files: Int)

/** Qué se limpia. Aquí se añaden categorías. */
class Category(val name: String, val detail: String, val selected: Boolean, val match: (File, File, Long) -> Boolean) {
    var items = emptyList<Item>()
    val size get() = items.sumOf { it.size }
}

object Cleaner {
    private const val WEEK = 7L * 24 * 3600 * 1000
    private val temporary = setOf("tmp", "temp", "crdownload", "part", "partial")
    private val media = setOf("DCIM", "Pictures", "Movies", "Music")

    fun categories() = listOf(
        Category("Archivos temporales y descargas a medias", "Terminan en .tmp, .temp, .part, .partial o .crdownload y llevan más de 7 días sin cambios.", true) { file, _, now ->
            file.extension.lowercase() in temporary && now - file.lastModified() > WEEK
        },
        Category("Miniaturas", "Copias pequeñas de tus fotos y vídeos. Android las vuelve a crear cuando hacen falta.", false) { file, root, _ ->
            val dir = file.parentFile
            dir != null && dir.name == ".thumbnails" && dir.parentFile?.parentFile == root && dir.parentFile?.name in media && file.extension.lowercase() == "jpg"
        },
        Category("Instaladores APK", "Archivos para instalar aplicaciones. Las que ya están instaladas no los necesitan.", false) { file, _, _ ->
            file.extension.lowercase() in setOf("apk", "apks", "xapk", "apkm")
        },
        Category("Papelera de Android", "Fotos, vídeos y otros archivos que ya enviaste a la papelera. Después no se podrán recuperar.", false) { file, _, _ ->
            Regex("""\.trashed-\d+-.+""").matches(file.name)
        })

    fun analyze(roots: List<File>, now: Long, cancel: Cancel): List<Category> {
        val all = categories()
        val found = all.map { ArrayList<Item>() }
        for (root in roots) Storage.walk(root, cancel, { it.path != "${root.path}/${Storage.TRASH}" }) { file ->
            val index = all.indexOfFirst { it.match(file, root, now) }
            if (index >= 0) found[index].add(Item(file))
        }
        all.forEachIndexed { i, category -> category.items = found[i].sortedByDescending { it.size } }
        return all
    }
}
