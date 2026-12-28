using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Controllers;
using DroidDeck.Lib.Webcam;
using DroidDeck.Services;
using SkiaSharp;
using Xunit;

namespace DroidDeck.Tests
{
    public class WebcamStreamServiceTests
    {
        private static byte[] MakeJpeg(int width, int height, SKColor color)
        {
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
            using var surface = SKSurface.Create(info);
            surface.Canvas.Clear(color);
            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
            return data.ToArray();
        }

        [Fact]
        public void SemQuadro_NenhumaLeituraEhVerdadeira()
        {
            using var svc = new WebcamStreamService(enableSharedMemory: false);
            Assert.Null(svc.Latest.Frame);
            Assert.Equal(0, svc.Latest.Version);
            Assert.False(svc.TryGetSince(0, out _, out var current));
            Assert.Equal(0, current);
        }

        [Fact]
        public void Publicar_SobeVersaoESoEntregaQuadroNovo()
        {
            using var svc = new WebcamStreamService(enableSharedMemory: false);
            svc.Publish(Encoding.UTF8.GetBytes("um"));
            Assert.True(svc.TryGetSince(0, out var frame, out var version));
            Assert.Equal("um", Encoding.UTF8.GetString(frame));
            Assert.Equal(1, version);

            // O stream já viu a versão 1: nada novo para entregar.
            Assert.False(svc.TryGetSince(version, out _, out _));

            svc.Publish(Encoding.UTF8.GetBytes("dois"));
            Assert.True(svc.TryGetSince(version, out frame, out version));
            Assert.Equal("dois", Encoding.UTF8.GetString(frame));
            Assert.Equal(2, version);
            Assert.Equal("dois", Encoding.UTF8.GetString(svc.Latest.Frame!));
        }

        [Fact]
        public async Task WaitNextFrameAsync_AcordaImediatamenteAoPublicar()
        {
            using var svc = new WebcamStreamService(enableSharedMemory: false);
            var waiter = svc.WaitNextFrameAsync(0, CancellationToken.None);
            Assert.False(waiter.IsCompleted);

            var payload = Encoding.UTF8.GetBytes("frame-1");
            svc.Publish(payload);

            var (frame, version) = await waiter.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, version);
            Assert.Equal(payload, frame);
        }

        [Fact]
        public void UnwrapFrame_InterpretaEnvelopeDDW_OuDeixaJpegCru()
        {
            var rawJpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x01 };
            var (plain, rot0, mir0) = WebcamStreamController.UnwrapFrame(rawJpeg);
            Assert.Equal(rawJpeg, plain);
            Assert.Equal(0, rot0);
            Assert.False(mir0);

            // 'D','D','W', 0x11 => 90 graus + espelho horizontal
            var wrapped = new byte[] { (byte)'D', (byte)'D', (byte)'W', 0x11, 0xFF, 0xD8, 0xAA };
            var (unwrapped, rot90, mir1) = WebcamStreamController.UnwrapFrame(wrapped);
            Assert.Equal(new byte[] { 0xFF, 0xD8, 0xAA }, unwrapped);
            Assert.Equal(90, rot90);
            Assert.True(mir1);
        }

        [Fact]
        public void SharedMemory_GravaHeaderEDoubleBuffer_ComRotacao()
        {
            var path = Path.Combine(Path.GetTempPath(), $"dd-cam-test-{Guid.NewGuid():N}.shm");
            try
            {
                using var shm = new WebcamSharedMemory(path);
                Assert.True(shm.IsAvailable);

                // 160x90 rotacionado 90 graus vira 90x160 e gera JPEG orientado
                var jpeg = MakeJpeg(160, 90, SKColors.Red);
                var r1 = shm.WriteJpeg(jpeg, rotationDegrees: 90, mirror: false);
                Assert.NotNull(r1);
                Assert.Equal((90, 160), (r1!.Value.Width, r1.Value.Height));
                Assert.NotNull(r1.Value.OrientedJpeg);

                var h1 = shm.ReadHeader();
                Assert.Equal(WebcamSharedMemory.MagicValue, h1.Magic);
                Assert.Equal(WebcamSharedMemory.ProtocolVersion, h1.Version);
                Assert.Equal(1, h1.ActiveSlot);
                Assert.Equal(90, h1.Width);
                Assert.Equal(160, h1.Height);
                Assert.Equal(90 * 4, h1.Stride);
                Assert.Equal(1, h1.Sequence);
                Assert.True(h1.TimestampTicks > 0);

                // Segundo quadro alterna o slot para 0 (double-buffer)
                var r2 = shm.WriteJpeg(jpeg, rotationDegrees: 0, mirror: true);
                Assert.NotNull(r2);
                Assert.Equal((160, 90), (r2!.Value.Width, r2.Value.Height));
                var h2 = shm.ReadHeader();
                Assert.Equal(0, h2.ActiveSlot);
                Assert.Equal(2, h2.Sequence);

                shm.Clear();
                Assert.Equal(0, shm.ReadHeader().TimestampTicks);
            }
            finally
            {
                try { File.Delete(path); } catch { }
            }
        }

        [Fact]
        public void Privacidade_LimpaSharedMemoryPublicaLogoEBloqueiaQuadrosAoVivo()
        {
            using var svc = new WebcamStreamService(enableSharedMemory: false);
            var changedEvents = 0;
            svc.PrivacyChanged += _ => changedEvents++;

            var live1 = MakeJpeg(64, 48, SKColors.Blue);
            svc.Publish(live1);
            var vLive = svc.Latest.Version;
            Assert.Equal(live1, svc.Latest.Frame);

            // Liga privacidade: publica JPEG de standby (logo DroidDeck) e ignora novos frames.
            Assert.True(svc.SetPrivacy(true));
            Assert.True(svc.PrivacyMode);
            Assert.Equal(1, changedEvents);
            var standby = svc.Latest.Frame;
            Assert.NotNull(standby);
            Assert.NotEqual(live1, standby);
            Assert.True(svc.Latest.Version > vLive);

            var vPrivacy = svc.Latest.Version;
            var liveBlocked = MakeJpeg(64, 48, SKColors.Green);
            svc.Publish(liveBlocked);
            Assert.Equal(vPrivacy, svc.Latest.Version);
            Assert.Equal(standby, svc.Latest.Frame);

            // Desliga privacidade: próximo quadro ao vivo volta a passar normalmente.
            Assert.False(svc.TogglePrivacy());
            Assert.False(svc.PrivacyMode);
            Assert.Equal(2, changedEvents);

            svc.Publish(liveBlocked);
            Assert.Equal(liveBlocked, svc.Latest.Frame);
            Assert.True(svc.Latest.Version > vPrivacy);
        }

        [Fact]
        public async Task MarkDisconnected_PublicaStandbyEAcordaConsumidores()
        {
            using var svc = new WebcamStreamService(enableSharedMemory: false);
            var live = MakeJpeg(64, 48, SKColors.Blue);
            svc.Publish(live);
            var vLive = svc.Latest.Version;

            var waiter = svc.WaitNextFrameAsync(vLive, CancellationToken.None);
            Assert.False(waiter.IsCompleted);

            svc.MarkDisconnected();

            var (frame, version) = await waiter.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(version > vLive);
            Assert.NotEqual(live, frame);
            Assert.Equal(svc.GetStandbyJpeg(), frame);

            // Quadro de standby tem 1280x720, fundo escuro (#141820) nos cantos e logo amarela (#F5B301) no centro.
            using var bmp = SKBitmap.Decode(frame);
            Assert.NotNull(bmp);
            Assert.Equal(1280, bmp!.Width);
            Assert.Equal(720, bmp.Height);
            var corner = bmp.GetPixel(10, 10);
            Assert.InRange(corner.Red, 15, 30);
            Assert.InRange(corner.Green, 18, 34);
            Assert.InRange(corner.Blue, 24, 42);
            var center = bmp.GetPixel(640, 360);
            Assert.True(center.Red > 200 && center.Green > 150 && center.Blue < 40);
        }

        [Fact]
        public void MarkDisconnected_ComPrivacidade_MantemPrivacidadeEVoltaParaStandbyAoDesligar()
        {
            using var svc = new WebcamStreamService(enableSharedMemory: false);
            svc.Publish(MakeJpeg(64, 48, SKColors.Blue));
            svc.SetPrivacy(true);
            var privacyFrame = svc.Latest.Frame;
            var vPrivacy = svc.Latest.Version;

            // Desconectar com privacidade ativa mantém o cartão de privacidade.
            svc.MarkDisconnected();
            Assert.Equal(privacyFrame, svc.Latest.Frame);
            Assert.Equal(vPrivacy, svc.Latest.Version);

            // Ao desligar privacidade sem transmissor ativo, troca para o standby padrão (sem texto).
            svc.SetPrivacy(false);
            Assert.Equal(svc.GetStandbyJpeg(), svc.Latest.Frame);
            Assert.True(svc.Latest.Version > vPrivacy);
        }
    }
}
