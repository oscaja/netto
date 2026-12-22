// Papelera propia: Android solo tiene una para fotos, vídeos y música, y Netto también quita otros archivos.
package io.github.oscaja.netto

import java.io.File
import java.io.IOException
import java.util.UUID

class Trashed(val file: File, val origin: File, val date: Long, internal val folder: File) { val size = file.length() }

/** Cada archivo va a una carpeta suya con una nota de dónde estaba. Está en la misma unidad, así que moverlo no lo copia. */
class Trash(private val roots: List<File>) {
    private fun dir(root: File) = File(root, Storage.TRASH)

    fun list(): List<Trashed> = roots.flatMap { root ->
        (dir(root).listFiles() ?: emptyArray()).mapNotNull { folder ->
            val note = File(folder, NOTE)
            val file = File(folder, CONTENT).listFiles()?.singleOrNull() ?: return@mapNotNull null
            val origin = try { File(note.readText()) } catch (_: IOException) { return@mapNotNull null }
            // Una nota manipulada no debe escribir fuera del almacenamiento.
            if (!origin.canonicalPath.startsWith(root.canonicalPath + "/")) null else Trashed(file, origin, note.lastModified(), folder)
        }
    }.sortedByDescending { it.date }

    fun move(items: List<Item>): DeleteResult {
        val done = items.filter { it.unchanged() && move(it.file) }
        return DeleteResult(done, items.size - done.size)
    }

    private fun move(file: File): Boolean {
        val root = roots.filter { file.path.startsWith(it.path + "/") }.maxByOrNull { it.path.length } ?: return false
        val folder = File(dir(root), UUID.randomUUID().toString())
        val content = File(folder, CONTENT)
        if (!content.mkdirs()) return false
        return try {
            File(dir(root), ".nomedia").createNewFile() // para que la galería no enseñe lo que hay aquí
            File(folder, NOTE).writeText(file.path)
            file.renameTo(File(content, file.name)).also { if (!it) discard(folder) }
        } catch (_: IOException) { discard(folder); false }
    }

    /** Solo quita carpetas vacías: si el archivo hubiera llegado a moverse, se conserva. */
    private fun discard(folder: File) {
        if (File(folder, CONTENT).delete()) { File(folder, NOTE).delete(); folder.delete() }
    }

    /** Devuelve el archivo a su sitio. Si allí hay otro con ese nombre, no lo pisa. */
    fun restore(item: Trashed): File? {
        val parent = item.origin.parentFile ?: return null
        if (!parent.isDirectory && !parent.mkdirs()) return null
        var target = item.origin
        var n = 1
        while (target.exists()) target = File(parent, item.origin.nameWithoutExtension + " (${n++})" + item.origin.extension.let { if (it.isEmpty()) "" else ".$it" })
        if (!item.file.renameTo(target)) return null
        discard(item.folder)
        return target
    }

    fun delete(items: List<Trashed>): Int = items.count { item -> item.file.delete().also { if (it) discard(item.folder) } }

    private companion object { const val NOTE = "origen.txt"; const val CONTENT = "archivo" }
}
