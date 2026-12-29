using DroidDeck.Auth;
using QRCoder;

namespace DroidDeck.Lib
{
    /// <summary>
    /// Monta os dados de pareamento (URI + QR) compartilhados pela janela de bandeja
    /// e pelo modo de diagnóstico --print-pairing.
    /// </summary>
    public static class PairingInfo
    {
        public const int Port = 4787;
        public const int DefaultHttpsPort = 4788;

        /// <summary>Porta HTTPS local (0 desativa; pode sobrescrever com DROIDDECK_HTTPS_PORT).</summary>
        public static int HttpsPort
        {
            get
            {
                var raw = System.Environment.GetEnvironmentVariable("DROIDDECK_HTTPS_PORT");
                if (int.TryParse(raw, out var parsed) && parsed >= 0 && parsed <= 65535)
                    return parsed;
                return DefaultHttpsPort;
            }
        }

        /// <summary>URI escaneada pelo app: droiddeck://pair?ip=..&port=..&key=..&httpsPort=..&fp=..</summary>
        public static string BuildUri()
        {
            var ip = NetworkInfo.GetLanIp();
            var key = ApiKeyProvider.GetKey();
            var uri = $"droiddeck://pair?ip={ip}&port={Port}&key={key}";
            var httpsPort = HttpsPort;
            if (httpsPort > 0 && LocalTlsCertProvider.GetFingerprintSha256() is { Length: > 0 } fp)
                uri += $"&httpsPort={httpsPort}&fp={fp}";
            return uri;
        }

        /// <summary>
        /// Endereco do deck no navegador (iPhone, tablet, outro PC), ja com a chave: a camera
        /// abre direto e a pagina guarda a chave e a tira da barra de endereco.
        /// </summary>
        public static string BuildBrowserUrl()
        {
            var ip = NetworkInfo.GetLanIp();
            var key = ApiKeyProvider.GetKey();
            return $"http://{ip}:{Port}/?pair={System.Uri.EscapeDataString(key)}";
        }

        public static byte[] BuildQrPng(string uri, int pixelsPerModule = 10)
        {
            var generator = new QRCodeGenerator();
            var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
            return new PngByteQRCode(data).GetGraphic(pixelsPerModule);
        }
    }
}
