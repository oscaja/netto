// Miniaturas de fotos y vídeos, e iconos de aplicaciones, para reconocer de un vistazo lo que sale en las listas.
package io.github.oscaja.netto

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.drawable.Drawable
import android.media.ThumbnailUtils
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.util.LruCache
import android.util.Size
import android.view.View
import android.widget.ImageView
import java.io.File
import java.util.concurrent.Executors

/** badge se ve mientras carga, o siempre si no hay imagen. */
class Picture(val key: String, val badge: String, val load: (Context, Int) -> Bitmap?)

object Pictures {
    private val cache = object : LruCache<String, Bitmap>(12_000_000) { override fun sizeOf(key: String, value: Bitmap) = value.byteCount }
    private val none = object : LruCache<String, Boolean>(2000) {}
    private val pool = Executors.newFixedThreadPool(3) { r -> Thread(r).apply { isDaemon = true; priority = Thread.MIN_PRIORITY } }
    private val main = Handler(Looper.getMainLooper())

    fun show(view: ImageView, p: Picture, px: Int) {
        view.tag = p.key
        val ready = cache.get(p.key)
        view.setImageBitmap(ready)
        view.visibility = if (ready == null) View.INVISIBLE else View.VISIBLE
        if (ready != null || none.get(p.key) != null) return
        val c = view.context.applicationContext
        pool.execute {
            // Al pasar la lista deprisa, la fila puede ser ya de otro archivo.
            if (view.tag != p.key) return@execute
            val made = try { p.load(c, px) } catch (_: Exception) { null } catch (_: OutOfMemoryError) { null }
            if (made == null) none.put(p.key, true) else cache.put(p.key, made)
            main.post { if (made != null && view.tag == p.key) { view.setImageBitmap(made); view.visibility = View.VISIBLE } }
        }
    }

    fun app(pkg: String) = Picture("app:$pkg", "", { c, px -> draw(c.packageManager.getApplicationIcon(pkg), px) })

    /** name es el nombre que se enseña: en la papelera, el original. */
    fun file(file: File, name: String = file.name): Picture {
        val extension = name.substringAfterLast('.', "").lowercase()
        return Picture("${file.path}:${file.lastModified()}", extension.uppercase().take(4)) { c, px -> when {
            extension in Kind.PHOTO.extensions -> photo(file, px)
            extension in Kind.VIDEO.extensions -> video(file, px)
            extension == "apk" -> c.packageManager.getPackageArchiveInfo(file.path, 0)?.applicationInfo?.let { it.sourceDir = file.path; it.publicSourceDir = file.path; draw(it.loadIcon(c.packageManager), px) }
            else -> null
        } }
    }

    private fun draw(d: Drawable, px: Int) = Bitmap.createBitmap(px, px, Bitmap.Config.ARGB_8888).also { d.setBounds(0, 0, px, px); d.draw(Canvas(it)) }

    private fun photo(file: File, px: Int): Bitmap? {
        if (Build.VERSION.SDK_INT >= 29) return ThumbnailUtils.createImageThumbnail(file, Size(px, px), null)
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(file.path, o)
        o.inSampleSize = 1
        while (minOf(o.outWidth, o.outHeight) / (o.inSampleSize * 2) >= px) o.inSampleSize *= 2
        o.inJustDecodeBounds = false
        return BitmapFactory.decodeFile(file.path, o)?.let { ThumbnailUtils.extractThumbnail(it, px, px) }
    }

    @Suppress("DEPRECATION") // la función nueva solo existe desde Android 10
    private fun video(file: File, px: Int): Bitmap? = if (Build.VERSION.SDK_INT >= 29) ThumbnailUtils.createVideoThumbnail(file, Size(px, px), null)
        else ThumbnailUtils.createVideoThumbnail(file.path, android.provider.MediaStore.Images.Thumbnails.MICRO_KIND)
}
