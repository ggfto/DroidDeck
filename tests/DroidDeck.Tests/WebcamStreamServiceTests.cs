using System.Text;
using DroidDeck.Services;
using Xunit;

namespace DroidDeck.Tests
{
    public class WebcamStreamServiceTests
    {
        [Fact]
        public void SemQuadro_NenhumaLeituraEhVerdadeira()
        {
            var svc = new WebcamStreamService();
            Assert.Null(svc.Latest.Frame);
            Assert.Equal(0, svc.Latest.Version);
            Assert.False(svc.TryGetSince(0, out _, out var current));
            Assert.Equal(0, current);
        }

        [Fact]
        public void Publicar_SobeVersaoESoEntregaQuadroNovo()
        {
            var svc = new WebcamStreamService();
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
    }
}
