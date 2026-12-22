using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;

namespace DroidDeck.Lib.Webcam
{
    /// <summary>
    /// Buffer em memória compartilhada (arquivo mapeado) para entregar quadros decodificados
    /// (BGRA32) às câmeras virtuais nativas do Windows (DirectShow e Windows 11 Media Foundation
    /// Frame Server) sem exigir privilégio SeCreateGlobalPrivilege nem driver de kernel.
    ///
    /// Layout binário (little-endian, 64 bytes de cabeçalho + 2 slots de 1920x1080x4):
    ///   [00..03] uint32 Magic = 0x4D414344 ("DCAM")
    ///   [04..07] uint32 Version = 1
    ///   [08..11] int32  ActiveSlot (0 ou 1)
    ///   [12..15] int32  Format (1 = BGRA32 top-down)
    ///   [16..19] int32  Width
    ///   [20..23] int32  Height
    ///   [24..27] int32  Stride (Width * 4)
    ///   [28..31] int32  SlotBytes (MaxWidth * MaxHeight * 4)
    ///   [32..39] int64  Sequence (0 = sem quadro ativo)
    ///   [40..47] int64  TimestampUtcTicks
    ///   [48..51] int32  FpsHint
    ///   [52..63] reservado (0)
    ///   [64..]   Slot 0 (SlotBytes) seguido de Slot 1 (SlotBytes)
    /// </summary>
    public sealed class WebcamSharedMemory : IDisposable
    {
        public const uint MagicValue = 0x4D414344; // "DCAM"
        public const uint ProtocolVersion = 1;
        public const int FormatBgra32 = 1;
        public const int HeaderBytes = 64;
        public const int MaxWidth = 1920;
        public const int MaxHeight = 1080;
        public const int SlotBytes = MaxWidth * MaxHeight * 4;
        public const long TotalBytes = HeaderBytes + (long)SlotBytes * 2;
        public const int FlagStaticFrame = 1;

        private readonly object _lock = new();
        private FileStream? _file;
        private MemoryMappedFile? _mmf;
        private MemoryMappedViewAccessor? _view;
        private SKBitmap? _transformBuffer;
        private int _activeSlot;
        private long _sequence;
        private bool _disposed;

        public string FilePath { get; }
        public bool IsAvailable => _view != null && !_disposed;

        public WebcamSharedMemory(string? customPath = null)
        {
            FilePath = customPath ?? DefaultPath();
            TryOpen();
        }

        /// <summary>
        /// Caminho padrão acessível tanto por processos do usuário (DirectShow) quanto pelo
        /// Windows Frame Server / AppContainer (Media Foundation no Windows 11).
        /// </summary>
        public static string DefaultPath()
        {
            if (OperatingSystem.IsWindows())
            {
                var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (!string.IsNullOrWhiteSpace(common))
                    return Path.Combine(common, "DroidDeck", "Camera", "frame.shm");
            }
            return Path.Combine(Path.GetTempPath(), "droiddeck-webcam.shm");
        }

        private void TryOpen()
        {
            try
            {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                _file = new FileStream(FilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.ReadWrite | FileShare.Delete);
                if (_file.Length < TotalBytes)
                    _file.SetLength(TotalBytes);

                _mmf = MemoryMappedFile.CreateFromFile(_file, mapName: null, capacity: TotalBytes,
                    MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false);
                _view = _mmf.CreateViewAccessor(0, TotalBytes, MemoryMappedFileAccess.ReadWrite);

                WriteInitialHeader();
            }
            catch
            {
                Cleanup();
            }
        }

        private void WriteInitialHeader()
        {
            if (_view == null) return;
            _view.Write(0, MagicValue);
            _view.Write(4, ProtocolVersion);
            _view.Write(8, 0);              // ActiveSlot
            _view.Write(12, FormatBgra32);  // Format
            _view.Write(16, 0);             // Width
            _view.Write(20, 0);             // Height
            _view.Write(24, 0);             // Stride
            _view.Write(28, SlotBytes);     // SlotBytes
            _view.Write(32, 0L);            // Sequence
            _view.Write(40, 0L);            // TimestampUtcTicks
            _view.Write(48, 30);            // FpsHint
            _view.Write(52, 0);             // Flags
        }

        /// <summary>
        /// Decodifica JPEG (aplicando rotação/espelho se pedido), converte para BGRA32
        /// respeitando o teto 1920x1080 e publica no próximo slot (double-buffer lock-free).
        /// Retorna as dimensões efetivas gravadas, ou null se o JPEG for inválido.
        /// Só re-codifica JPEG orientado quando <paramref name="encodeOrientedJpeg"/> é true
        /// (economiza CPU quando não há assinantes MJPEG).
        /// </summary>
        public (int Width, int Height, byte[]? OrientedJpeg)? WriteJpeg(
            byte[] jpeg,
            int rotationDegrees = 0,
            bool mirror = false,
            int fpsHint = 30,
            bool encodeOrientedJpeg = true)
        {
            if (_disposed || jpeg.Length == 0) return null;

            using var decoded = SKBitmap.Decode(jpeg);
            if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0) return null;

            SKBitmap source = decoded;
            var rot = ((rotationDegrees % 360) + 360) % 360;
            var swapsAxes = rot == 90 || rot == 270;
            var targetW = swapsAxes ? decoded.Height : decoded.Width;
            var targetH = swapsAxes ? decoded.Width : decoded.Height;

            // Reduz proporcionalmente se passar do teto do slot (1920x1080).
            var scale = Math.Min(1.0, Math.Min((double)MaxWidth / targetW, (double)MaxHeight / targetH));
            var outW = Math.Max(2, ((int)Math.Round(targetW * scale)) & ~1);
            var outH = Math.Max(2, ((int)Math.Round(targetH * scale)) & ~1);

            var needsTransform = rot != 0 || mirror || outW != decoded.Width || outH != decoded.Height
                || decoded.ColorType != SKColorType.Bgra8888;

            if (needsTransform)
            {
                if (_transformBuffer == null || _transformBuffer.Width != outW || _transformBuffer.Height != outH)
                {
                    _transformBuffer?.Dispose();
                    var info = new SKImageInfo(outW, outH, SKColorType.Bgra8888, SKAlphaType.Opaque);
                    _transformBuffer = new SKBitmap(info);
                }
                using var canvas = new SKCanvas(_transformBuffer);
                canvas.Translate(outW / 2f, outH / 2f);
                if (mirror) canvas.Scale(-1f, 1f);
                if (rot != 0) canvas.RotateDegrees(rot);
                var drawW = swapsAxes ? outH : outW;
                var drawH = swapsAxes ? outW : outH;
                using var img = SKImage.FromBitmap(decoded);
                // Rotação pura de 90/180/270° sem escala não precisa de filtro bilinear.
                var sampling = (outW == targetW && outH == targetH)
                    ? SKSamplingOptions.Default
                    : new SKSamplingOptions(SKFilterMode.Linear);
                canvas.DrawImage(img,
                    new SKRect(-drawW / 2f, -drawH / 2f, drawW / 2f, drawH / 2f),
                    sampling);
                source = _transformBuffer;
            }

            WriteBgra(source.GetPixels(), source.Width, source.Height, source.RowBytes, fpsHint);

            byte[]? orientedJpeg = null;
            if (encodeOrientedJpeg && (rot != 0 || mirror))
            {
                using var outImg = SKImage.FromBitmap(source);
                using var encoded = outImg.Encode(SKEncodedImageFormat.Jpeg, 78);
                orientedJpeg = encoded?.ToArray();
            }
            return (source.Width, source.Height, orientedJpeg);
        }

        /// <summary>Grava um buffer BGRA32 direto no slot inativo e publica atomicamente o índice + sequência.</summary>
        public void WriteBgra(IntPtr pixels, int width, int height, int rowBytes, int fpsHint = 30, int flags = 0)
        {
            if (pixels == IntPtr.Zero || width <= 0 || height <= 0 || width > MaxWidth || height > MaxHeight)
                return;

            lock (_lock)
            {
                if (_disposed || _view == null) return;

                var nextSlot = 1 - _activeSlot;
                var slotOffset = HeaderBytes + (long)nextSlot * SlotBytes;
                var dstStride = width * 4;

                if (rowBytes == dstStride)
                {
                    var byteCount = dstStride * height;
                    var tmp = System.Buffers.ArrayPool<byte>.Shared.Rent(byteCount);
                    try
                    {
                        Marshal.Copy(pixels, tmp, 0, byteCount);
                        _view.WriteArray(slotOffset, tmp, 0, byteCount);
                    }
                    finally
                    {
                        System.Buffers.ArrayPool<byte>.Shared.Return(tmp);
                    }
                }
                else
                {
                    var row = System.Buffers.ArrayPool<byte>.Shared.Rent(dstStride);
                    try
                    {
                        for (int y = 0; y < height; y++)
                        {
                            Marshal.Copy(pixels + y * rowBytes, row, 0, dstStride);
                            _view.WriteArray(slotOffset + (long)y * dstStride, row, 0, dstStride);
                        }
                    }
                    finally
                    {
                        System.Buffers.ArrayPool<byte>.Shared.Return(row);
                    }
                }

                _sequence++;
                _activeSlot = nextSlot;

                _view.Write(16, width);
                _view.Write(20, height);
                _view.Write(24, dstStride);
                _view.Write(40, DateTime.UtcNow.Ticks);
                _view.Write(48, Math.Clamp(fpsHint, 1, 60));
                _view.Write(52, flags);
                Thread.MemoryBarrier();
                _view.Write(8, _activeSlot);
                Thread.MemoryBarrier();
                _view.Write(32, _sequence);
            }
        }

        /// <summary>Atualiza apenas o timestamp do quadro estático atual (mantém o filtro de privacidade vivo).</summary>
        public void TouchTimestamp()
        {
            lock (_lock)
            {
                if (_disposed || _view == null) return;
                _view.Write(40, DateTime.UtcNow.Ticks);
                Thread.MemoryBarrier();
            }
        }

        /// <summary>Marca o stream como inativo (câmera desligada/desconectada).</summary>
        public void Clear()
        {
            lock (_lock)
            {
                if (_disposed || _view == null) return;
                _view.Write(52, 0);
                _view.Write(40, 0L); // TimestampUtcTicks = 0 -> leitor entra em standby
                Thread.MemoryBarrier();
            }
        }

        /// <summary>Lê o cabeçalho atual (útil para testes e diagnóstico).</summary>
        public (uint Magic, uint Version, int ActiveSlot, int Width, int Height, int Stride, long Sequence, long TimestampTicks) ReadHeader()
        {
            lock (_lock)
            {
                if (_disposed || _view == null)
                    return (0, 0, 0, 0, 0, 0, 0, 0);
                return (
                    _view.ReadUInt32(0),
                    _view.ReadUInt32(4),
                    _view.ReadInt32(8),
                    _view.ReadInt32(16),
                    _view.ReadInt32(20),
                    _view.ReadInt32(24),
                    _view.ReadInt64(32),
                    _view.ReadInt64(40));
            }
        }

        private void Cleanup()
        {
            try { _transformBuffer?.Dispose(); } catch { }
            try { _view?.Dispose(); } catch { }
            try { _mmf?.Dispose(); } catch { }
            try { _file?.Dispose(); } catch { }
            _transformBuffer = null;
            _view = null;
            _mmf = null;
            _file = null;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                Clear();
                _disposed = true;
                Cleanup();
            }
        }
    }
}
