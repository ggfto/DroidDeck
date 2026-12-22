package br.com.guimaraesdona.companion

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.ImageFormat
import android.graphics.Rect
import android.graphics.YuvImage
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.CalendarContract
import android.provider.Settings
import androidx.core.app.ActivityCompat
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodChannel
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.concurrent.Executors

class MainActivity : FlutterActivity() {
    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        // Atualização do app: baixa o APK novo (feito no Dart) e abre o instalador do Android.
        // Sem permissão de instalar pacotes, abre os ajustes do Android e devolve "settings".
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "droiddeck/updater")
            .setMethodCallHandler { call, result ->
                if (call.method == "installApk") {
                    val path = call.argument<String>("path")
                    if (path == null) {
                        result.error("bad_args", "path ausente", null)
                    } else {
                        installApk(path, result)
                    }
                } else {
                    result.notImplemented()
                }
            }
        // Calendário do celular: próximos eventos das agendas sincronizadas
        // no aparelho (o Instances já expande recorrência). Usado pelo botão
        // "Calendário do celular"; sem permissão, pede na hora e responde depois.
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "droiddeck/device_calendar")
            .setMethodCallHandler { call, result ->
                if (call.method == "upcomingEvents") {
                    val days = call.argument<Int>("daysAhead") ?: 92
                    if (ContextCompat.checkSelfPermission(this, Manifest.permission.READ_CALENDAR) ==
                        PackageManager.PERMISSION_GRANTED
                    ) {
                        result.success(upcomingEvents(days))
                    } else {
                        // Vários botões podem pedir ao mesmo tempo: guarda todas as respostas.
                        pendingCalendarResults.add(result to days)
                        if (pendingCalendarResults.size == 1) {
                            ActivityCompat.requestPermissions(
                                this, arrayOf(Manifest.permission.READ_CALENDAR), calendarPermCode)
                        }
                    }
                } else {
                    result.notImplemented()
                }
            }
        // Webcam contínua: comprime YUV_420_888 vindo do CameraController.startImageStream
        // em JPEG via libjpeg-turbo nativo (YuvImage) numa thread dedicada (~4 ms em 720p).
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "droiddeck/webcam")
            .setMethodCallHandler { call, result ->
                if (call.method == "yuv420ToJpeg") {
                    val y = call.argument<ByteArray>("y")
                    val u = call.argument<ByteArray>("u")
                    val v = call.argument<ByteArray>("v")
                    val width = call.argument<Int>("width") ?: 0
                    val height = call.argument<Int>("height") ?: 0
                    val yRowStride = call.argument<Int>("yRowStride") ?: width
                    val uvRowStride = call.argument<Int>("uvRowStride") ?: width
                    val uvPixelStride = call.argument<Int>("uvPixelStride") ?: 1
                    val quality = (call.argument<Int>("quality") ?: 75).coerceIn(30, 95)
                    if (y == null || u == null || v == null || width <= 0 || height <= 0) {
                        result.error("bad_args", "frame inválido", null)
                        return@setMethodCallHandler
                    }
                    webcamExecutor.execute {
                        try {
                            val jpeg = encodeYuv420ToJpeg(
                                y, u, v, width, height, yRowStride, uvRowStride, uvPixelStride, quality
                            )
                            mainHandler.post { result.success(jpeg) }
                        } catch (e: Exception) {
                            mainHandler.post { result.error("encode_failed", e.message, null) }
                        }
                    }
                } else {
                    result.notImplemented()
                }
            }
    }

    private val mainHandler = Handler(Looper.getMainLooper())
    private val webcamExecutor = Executors.newSingleThreadExecutor()
    private var nv21Scratch: ByteArray = ByteArray(0)
    private val jpegOut = ByteArrayOutputStream(65536)

    override fun onDestroy() {
        webcamExecutor.shutdownNow()
        super.onDestroy()
    }

    private fun encodeYuv420ToJpeg(
        y: ByteArray,
        u: ByteArray,
        v: ByteArray,
        width: Int,
        height: Int,
        yRowStride: Int,
        uvRowStride: Int,
        uvPixelStride: Int,
        quality: Int
    ): ByteArray {
        val ySize = width * height
        val uvHeight = height / 2
        val uvWidth = width / 2
        val needed = ySize + uvWidth * uvHeight * 2
        if (nv21Scratch.size != needed) {
            nv21Scratch = ByteArray(needed)
        }
        val nv21 = nv21Scratch

        // Plano Y
        if (yRowStride == width && y.size >= ySize) {
            System.arraycopy(y, 0, nv21, 0, ySize)
        } else {
            var dst = 0
            for (row in 0 until height) {
                val src = row * yRowStride
                val len = minOf(width, y.size - src)
                if (len > 0) System.arraycopy(y, src, nv21, dst, len)
                dst += width
            }
        }

        // Planos V e U intercalados no formato NV21 (V, U, V, U...) sem checks extras no loop interno
        var dst = ySize
        val vLen = v.size
        val uLen = u.size
        if (uvPixelStride == 2) {
            for (row in 0 until uvHeight) {
                val rowOffset = row * uvRowStride
                val maxIdx = minOf(vLen, uLen) - 1
                val safeCols = if (rowOffset <= maxIdx) {
                    minOf(uvWidth, ((maxIdx - rowOffset) / 2) + 1)
                } else {
                    0
                }
                var idx = rowOffset
                for (col in 0 until safeCols) {
                    nv21[dst] = v[idx]
                    nv21[dst + 1] = u[idx]
                    dst += 2
                    idx += 2
                }
                for (col in safeCols until uvWidth) {
                    nv21[dst] = if (idx < vLen) v[idx] else 128.toByte()
                    nv21[dst + 1] = if (idx < uLen) u[idx] else 128.toByte()
                    dst += 2
                    idx += 2
                }
            }
        } else {
            for (row in 0 until uvHeight) {
                val rowOffset = row * uvRowStride
                var idx = rowOffset
                for (col in 0 until uvWidth) {
                    nv21[dst] = if (idx < vLen) v[idx] else 128.toByte()
                    nv21[dst + 1] = if (idx < uLen) u[idx] else 128.toByte()
                    dst += 2
                    idx += uvPixelStride
                }
            }
        }

        jpegOut.reset()
        val yuvImage = YuvImage(nv21, ImageFormat.NV21, width, height, null)
        yuvImage.compressToJpeg(Rect(0, 0, width, height), quality, jpegOut)
        return jpegOut.toByteArray()
    }

    private val pendingCalendarResults = mutableListOf<Pair<MethodChannel.Result, Int>>()

    private val calendarPermCode = 4211

    override fun onRequestPermissionsResult(
        requestCode: Int,
        permissions: Array<out String>,
        grantResults: IntArray
    ) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == calendarPermCode) {
            val pending = pendingCalendarResults.toList()
            pendingCalendarResults.clear()
            if (grantResults.isNotEmpty() && grantResults[0] == PackageManager.PERMISSION_GRANTED) {
                for ((result, days) in pending) result.success(upcomingEvents(days))
            } else {
                for ((result, _) in pending) result.error("denied", "sem permissão de calendário", null)
            }
        }
    }

    private fun upcomingEvents(daysAhead: Int): List<Map<String, Any?>> {
        val begin = System.currentTimeMillis()
        val end = begin + daysAhead.toLong() * 24L * 3600L * 1000L
        val uri = CalendarContract.Instances.CONTENT_URI.buildUpon()
            .appendPath(begin.toString())
            .appendPath(end.toString())
            .build()
        val projection = arrayOf(
            CalendarContract.Instances.TITLE,
            CalendarContract.Instances.BEGIN,
            CalendarContract.Instances.END,
            CalendarContract.Instances.ALL_DAY
        )
        val out = mutableListOf<Map<String, Any?>>()
        try {
            contentResolver.query(uri, projection, null, null, "${CalendarContract.Instances.BEGIN} ASC")
                ?.use { c ->
                    while (c.moveToNext() && out.size < 50) {
                        val title = c.getString(0) ?: continue
                        if (title.isBlank()) continue
                        out.add(mapOf(
                            "title" to title,
                            "begin" to c.getLong(1),
                            "end" to c.getLong(2),
                            "allDay" to (c.getInt(3) != 0)
                        ))
                    }
                }
        } catch (e: Exception) {
            // Sem permissão ou provedor indisponível: lista vazia (o botão mostra "nada na agenda").
        }
        return out
    }

    private fun installApk(path: String, result: MethodChannel.Result) {
        val apk = File(path)
        if (!apk.exists()) {
            result.error("missing", "apk não baixado", null)
            return
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !packageManager.canRequestPackageInstalls()) {
            val intent = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName"))
            intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            startActivity(intent)
            result.success("settings")
            return
        }
        val uri = FileProvider.getUriForFile(this, "$packageName.fileprovider", apk)
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "application/vnd.android.package-archive")
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        }
        try {
            startActivity(intent)
            result.success("installer")
        } catch (e: Exception) {
            result.error("install_failed", e.message, null)
        }
    }
}
