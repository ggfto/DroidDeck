using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Lib;
using DroidDeck.Lib.Webcam;
using SkiaSharp;

namespace DroidDeck.Services
{
    /// <summary>
    /// Guarda o quadro mais recente da câmera do celular (JPEG), sinaliza imediatamente os
    /// consumidores MJPEG (zero polling) e alimenta a Shared Memory BGRA32 em segundo plano
    /// (1 slot, descartando quadros velhos para manter latência mínima) para as câmeras
    /// virtuais nativas (DirectShow / Media Foundation).
    /// </summary>
    public class WebcamStreamService : IDisposable
    {
        private readonly object _gate = new();
        private byte[]? _frame;
        private long _version;
        private DateTimeOffset _at;
        private int _width;
        private int _height;
        private double _fps;
        private long _lastFpsWindowTicks = Stopwatch.GetTimestamp();
        private int _framesInWindow;

        private TaskCompletionSource<bool> _signal = NewSignal();
        private int _mjpegSubscribers;
        private bool _privacy;
        private string? _privacyLang;
        private byte[]? _privacyJpeg;
        private byte[]? _standbyJpeg;
        private Timer? _privacyKeepAlive;
        private Timer? _staleTimer;

        /// <summary>Disparado quando o modo privacidade muda (pausa exibindo a logo do DroidDeck).</summary>
        public event Action<bool>? PrivacyChanged;

        public bool PrivacyMode
        {
            get { lock (_gate) return _privacy; }
        }

        // Worker dedicado para decodificar JPEG -> BGRA32 na Shared Memory sem travar o WebSocket.
        private readonly WebcamSharedMemory? _shm;
        private readonly object _pendingGate = new();
        private (byte[] Jpeg, int Rotation, bool Mirror)? _pending;
        private readonly SemaphoreSlim _pendingSignal = new(0, 1);
        private readonly CancellationTokenSource _cts = new();
        private readonly Task? _worker;
        private bool _disposed;

        public WebcamStreamService() : this(enableSharedMemory: true, customShmPath: null) { }

        public WebcamStreamService(bool enableSharedMemory, string? customShmPath = null)
        {
            if (enableSharedMemory)
            {
                _shm = new WebcamSharedMemory(customShmPath);
                if (_shm.IsAvailable)
                    _worker = Task.Run(ShmLoopAsync);
            }
        }

        private static TaskCompletionSource<bool> NewSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? SharedMemoryPath => _shm?.IsAvailable == true ? _shm.FilePath : null;

        /// <summary>Publica um quadro novo (sobe a versão, acorda streams MJPEG e enfileira decodificação p/ Shared Memory).</summary>
        public void Publish(byte[] jpeg, int rotationDegrees = 0, bool mirror = false)
        {
            var needsOrientation = (rotationDegrees % 360 != 0 || mirror) && _shm?.IsAvailable == true && !_disposed;
            TaskCompletionSource<bool>? toRelease = null;
            bool inPrivacy;
            lock (_gate)
            {
                _at = DateTimeOffset.UtcNow;
                inPrivacy = _privacy;

                _framesInWindow++;
                var now = Stopwatch.GetTimestamp();
                var elapsed = (now - _lastFpsWindowTicks) / (double)Stopwatch.Frequency;
                if (elapsed >= 1.0)
                {
                    _fps = Math.Round(_framesInWindow / elapsed, 1);
                    _framesInWindow = 0;
                    _lastFpsWindowTicks = now;
                }

                if (!inPrivacy && (!needsOrientation || Volatile.Read(ref _mjpegSubscribers) == 0))
                {
                    _frame = jpeg;
                    _version++;
                    toRelease = _signal;
                    _signal = NewSignal();
                }
            }
            toRelease?.TrySetResult(true);

            // Se o transmissor cair sem fechar o WebSocket, entra em standby após 3,2s (mesmo teto da câmera virtual).
            if (!_disposed)
            {
                _staleTimer ??= new Timer(_ => HandleStaleTimeout(), null, Timeout.Infinite, Timeout.Infinite);
                try { _staleTimer.Change(3200, Timeout.Infinite); } catch (ObjectDisposedException) { }
            }

            // Em modo privacidade, não envia quadros ao vivo para a Shared Memory nem MJPEG.
            if (inPrivacy) return;

            if (_shm != null && _shm.IsAvailable && !_disposed)
            {
                lock (_pendingGate)
                {
                    // Sobrescreve quadro ainda não decodificado: sempre prioriza o mais novo (baixa latência).
                    _pending = (jpeg, rotationDegrees, mirror);
                }
                if (_pendingSignal.CurrentCount == 0)
                {
                    try { _pendingSignal.Release(); } catch (SemaphoreFullException) { }
                }
            }
        }

        /// <summary>Alterna o modo privacidade (pausa a câmera e mostra a logo do DroidDeck).</summary>
        public bool TogglePrivacy() => SetPrivacy(!PrivacyMode);

        /// <summary>Liga ou desliga o modo privacidade. Devolve o estado resultante.</summary>
        public bool SetPrivacy(bool enabled)
        {
            TaskCompletionSource<bool>? toRelease = null;
            bool changed;
            byte[]? privacyJpeg = null;
            lock (_gate)
            {
                changed = _privacy != enabled;
                _privacy = enabled;
                if (enabled)
                {
                    privacyJpeg = PublishPrivacyCardLocked();
                    if (privacyJpeg != null)
                    {
                        _frame = privacyJpeg;
                        _version++;
                        toRelease = _signal;
                        _signal = NewSignal();
                    }
                }
                else
                {
                    var isLive = _at != default && (DateTimeOffset.UtcNow - _at) < TimeSpan.FromSeconds(3);
                    if (!isLive && _frame != null)
                    {
                        var standby = GetStandbyJpegLocked();
                        if (standby != null)
                        {
                            _frame = standby;
                            _version++;
                            toRelease = _signal;
                            _signal = NewSignal();
                        }
                    }
                }
            }

            if (enabled)
            {
                lock (_pendingGate) { _pending = null; }
                // Mantém o timestamp vivo enquanto o filtro de privacidade está ativo,
                // garantindo compatibilidade mesmo se o leitor não checar FlagStaticFrame.
                _privacyKeepAlive ??= new Timer(_ =>
                {
                    if (PrivacyMode && !_disposed) _shm?.TouchTimestamp();
                }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
                _privacyKeepAlive.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            }
            else
            {
                _privacyKeepAlive?.Change(Timeout.Infinite, Timeout.Infinite);
                _shm?.Clear();
            }

            toRelease?.TrySetResult(true);
            if (changed)
            {
                try { PrivacyChanged?.Invoke(enabled); } catch { }
            }
            return enabled;
        }

        /// <summary>
        /// Renderiza o cartão de privacidade 1280x720 (logo 3x3 do DroidDeck + nome "DroidDeck" +
        /// "Filtro de privacidade" + "Vídeo pausado"), publica na Shared Memory para a câmera
        /// virtual e retorna o JPEG para MJPEG.
        /// </summary>
        private byte[]? PublishPrivacyCardLocked()
        {
            var lang = L.Language;
            try
            {
                const int w = 1280;
                const int h = 720;
                using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using var canvas = new SKCanvas(bmp);

                // Fundo escuro com vinheta sutil central
                canvas.Clear(new SKColor(0x14, 0x18, 0x20));
                using (var glow = new SKPaint
                {
                    Shader = SKShader.CreateRadialGradient(
                        new SKPoint(w / 2f, h * 0.42f),
                        420f,
                        new[] { new SKColor(0xF5, 0xB3, 0x01, 0x22), new SKColor(0x14, 0x18, 0x20, 0x00) },
                        SKShaderTileMode.Clamp),
                })
                {
                    canvas.DrawRect(0, 0, w, h, glow);
                }

                // Logo 3x3 amarela do DroidDeck
                const float cell = 38f;
                const float gap = 10f;
                const float grid = cell * 3 + gap * 2;
                var gx0 = (w - grid) / 2f;
                var gy0 = 190f;
                using (var paint = new SKPaint
                {
                    Color = new SKColor(0xF5, 0xB3, 0x01),
                    IsAntialias = true,
                    Style = SKPaintStyle.Fill,
                })
                {
                    for (var r = 0; r < 3; r++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            var rect = new SKRect(
                                gx0 + c * (cell + gap),
                                gy0 + r * (cell + gap),
                                gx0 + c * (cell + gap) + cell,
                                gy0 + r * (cell + gap) + cell);
                            canvas.DrawRoundRect(rect, 7f, 7f, paint);
                        }
                    }
                }

                // Nome do app: "DroidDeck"
                using var titleTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
                using var bodyTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal) ?? SKTypeface.Default;
                using var semiTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) ?? bodyTypeface;

                using (var titleFont = new SKFont(titleTypeface, 56f))
                using (var titlePaint = new SKPaint { Color = SKColors.White, IsAntialias = true })
                {
                    canvas.DrawText("DroidDeck", w / 2f, gy0 + grid + 76f, SKTextAlign.Center, titleFont, titlePaint);
                }

                // Pílula "Filtro de privacidade"
                var pillText = L.T("Filtro de privacidade");
                using (var pillFont = new SKFont(semiTypeface, 24f))
                {
                    var pillWidth = pillFont.MeasureText(pillText) + 44f;
                    var pillTop = gy0 + grid + 104f;
                    var pillRect = new SKRect((w - pillWidth) / 2f, pillTop, (w + pillWidth) / 2f, pillTop + 44f);
                    using var pillBg = new SKPaint { Color = new SKColor(0xF5, 0xB3, 0x01, 0x26), IsAntialias = true };
                    using var pillBorder = new SKPaint { Color = new SKColor(0xF5, 0xB3, 0x01, 0x99), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f };
                    using var pillFg = new SKPaint { Color = new SKColor(0xF5, 0xB3, 0x01), IsAntialias = true };
                    canvas.DrawRoundRect(pillRect, 22f, 22f, pillBg);
                    canvas.DrawRoundRect(pillRect, 22f, 22f, pillBorder);
                    canvas.DrawText(pillText, w / 2f, pillTop + 30f, SKTextAlign.Center, pillFont, pillFg);
                }

                // Subtítulo "Vídeo pausado"
                var subText = L.T("Vídeo pausado");
                using (var subFont = new SKFont(bodyTypeface, 28f))
                using (var subPaint = new SKPaint { Color = new SKColor(0xB8, 0xC2, 0xD4), IsAntialias = true })
                {
                    canvas.DrawText(subText, w / 2f, gy0 + grid + 194f, SKTextAlign.Center, subFont, subPaint);
                }

                _shm?.WriteBgra(bmp.GetPixels(), w, h, bmp.RowBytes, fpsHint: 30, flags: WebcamSharedMemory.FlagStaticFrame);

                if (_privacyJpeg == null || _privacyLang != lang)
                {
                    using var img = SKImage.FromBitmap(bmp);
                    using var encoded = img.Encode(SKEncodedImageFormat.Jpeg, 85);
                    _privacyJpeg = encoded?.ToArray();
                    _privacyLang = lang;
                }
            }
            catch { }
            return _privacyJpeg;
        }

        /// <summary>
        /// Quadro de standby 1280x720 (fundo #141820 + ícone 3x3 amarelo do DroidDeck no centro),
        /// idêntico ao desenhado pela câmera virtual nativa (droiddeck_shm.h) quando desligada.
        /// </summary>
        public byte[]? GetStandbyJpeg()
        {
            lock (_gate) return GetStandbyJpegLocked();
        }

        private byte[]? GetStandbyJpegLocked()
        {
            if (_standbyJpeg != null) return _standbyJpeg;
            try
            {
                const int w = 1280;
                const int h = 720;
                using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using var canvas = new SKCanvas(bmp);
                canvas.Clear(new SKColor(0x14, 0x18, 0x20));

                // Mesma geometria do DrawStandbyBgra em native/common/droiddeck_shm.h
                const float cell = h / 18f; // 40px em 720p
                const float gap = cell / 4f; // 10px
                const float grid = cell * 3f + gap * 2f;
                const float gx0 = (w - grid) / 2f;
                const float gy0 = (h - grid) / 2f;

                using var paint = new SKPaint
                {
                    Color = new SKColor(0xF5, 0xB3, 0x01),
                    IsAntialias = false,
                    Style = SKPaintStyle.Fill,
                };
                for (var r = 0; r < 3; r++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        var x = gx0 + c * (cell + gap);
                        var y = gy0 + r * (cell + gap);
                        canvas.DrawRect(x, y, cell, cell, paint);
                    }
                }

                using var img = SKImage.FromBitmap(bmp);
                using var encoded = img.Encode(SKEncodedImageFormat.Jpeg, 85);
                _standbyJpeg = encoded?.ToArray();
            }
            catch { }
            return _standbyJpeg;
        }

        private void HandleStaleTimeout()
        {
            if (_disposed) return;
            bool stale;
            lock (_gate)
            {
                stale = !_privacy && _at != default && (DateTimeOffset.UtcNow - _at) >= TimeSpan.FromSeconds(3);
            }
            if (stale) MarkDisconnected();
        }

        /// <summary>
        /// Marca que o transmissor desconectou: limpa a Shared Memory e publica o quadro de standby
        /// para consumidores MJPEG (mantendo o cartão de privacidade caso o filtro esteja ativo).
        /// </summary>
        public void MarkDisconnected()
        {
            try { _staleTimer?.Change(Timeout.Infinite, Timeout.Infinite); } catch (ObjectDisposedException) { }
            TaskCompletionSource<bool>? toRelease = null;
            bool shouldClearShm;
            lock (_gate)
            {
                _fps = 0;
                _framesInWindow = 0;
                _at = default;
                shouldClearShm = !_privacy;
                if (!_privacy && _frame != null)
                {
                    var standby = GetStandbyJpegLocked();
                    if (standby != null && !ReferenceEquals(_frame, standby))
                    {
                        _frame = standby;
                        _version++;
                        toRelease = _signal;
                        _signal = NewSignal();
                    }
                }
            }
            if (shouldClearShm) _shm?.Clear();
            toRelease?.TrySetResult(true);
        }

        /// <summary>Último quadro, sua versão e quando chegou; frame nulo se ninguém transmitiu ainda.</summary>
        public (byte[]? Frame, long Version, DateTimeOffset At) Latest
        {
            get { lock (_gate) return (_frame, _version, _at); }
        }

        /// <summary>Estado atual do stream para UI/diagnóstico.</summary>
        public object GetStatus()
        {
            lock (_gate)
            {
                var active = _at != default && (DateTimeOffset.UtcNow - _at) < TimeSpan.FromSeconds(3);
                return new
                {
                    active,
                    version = _version,
                    fps = active ? _fps : 0,
                    width = _width,
                    height = _height,
                    sharedMemory = _shm?.IsAvailable == true,
                    privacy = _privacy,
                };
            }
        }

        /// <summary>Só devolve o quadro se a versão atual for maior que a pedida.</summary>
        public bool TryGetSince(long version, out byte[] frame, out long current)
        {
            lock (_gate)
            {
                current = _version;
                if (_frame == null || _version <= version)
                {
                    frame = Array.Empty<byte>();
                    return false;
                }
                frame = _frame;
                return true;
            }
        }

        /// <summary>Aguarda de forma reativa (sem polling) até chegar um quadro mais novo que <paramref name="afterVersion"/>.</summary>
        public async Task<(byte[] Frame, long Version)> WaitNextFrameAsync(long afterVersion, CancellationToken ct)
        {
            Interlocked.Increment(ref _mjpegSubscribers);
            try
            {
                while (true)
                {
                    Task<bool> waitTask;
                    lock (_gate)
                    {
                        if (_frame != null && _version > afterVersion)
                            return (_frame, _version);
                        waitTask = _signal.Task;
                    }
                    await waitTask.WaitAsync(ct).ConfigureAwait(false);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _mjpegSubscribers);
            }
        }

        private async Task ShmLoopAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    await _pendingSignal.WaitAsync(_cts.Token).ConfigureAwait(false);
                    (byte[] Jpeg, int Rotation, bool Mirror)? item;
                    lock (_pendingGate)
                    {
                        item = _pending;
                        _pending = null;
                    }
                    if (item == null || _shm == null) continue;

                    var needMjpeg = Volatile.Read(ref _mjpegSubscribers) > 0;
                    var res = _shm.WriteJpeg(
                        item.Value.Jpeg,
                        item.Value.Rotation,
                        item.Value.Mirror,
                        encodeOrientedJpeg: needMjpeg);
                    if (res != null)
                    {
                        TaskCompletionSource<bool>? toRelease = null;
                        lock (_gate)
                        {
                            _width = res.Value.Width;
                            _height = res.Value.Height;
                            if (res.Value.OrientedJpeg != null)
                            {
                                _frame = res.Value.OrientedJpeg;
                                _version++;
                                toRelease = _signal;
                                _signal = NewSignal();
                            }
                        }
                        toRelease?.TrySetResult(true);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _privacyKeepAlive?.Dispose(); } catch { }
            try { _staleTimer?.Dispose(); } catch { }
            try { _cts.Cancel(); } catch { }
            try { _worker?.Wait(500); } catch { }
            _pendingSignal.Dispose();
            _cts.Dispose();
            _shm?.Dispose();
        }
    }
}
