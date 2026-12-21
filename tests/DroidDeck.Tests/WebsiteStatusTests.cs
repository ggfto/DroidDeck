using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Services;
using Xunit;

namespace DroidDeck.Tests
{
    public class WebsiteStatusTests
    {
        // Relógio fixo dos testes de leitura: 14/dez/2026, 10h00 num fuso -03:00.
        private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(-3));

        private static string Event(string dtstart, string summary) => string.Join("\r\n",
            "BEGIN:VEVENT",
            "UID:1",
            dtstart,
            summary,
            "END:VEVENT");

        private static string Calendar(params string[] events) =>
            "BEGIN:VCALENDAR\r\n" + string.Join("\r\n", events) + "\r\nEND:VCALENDAR";

        [Fact]
        public void ParseIcs_EventoFuturoUtc()
        {
            var events = WebsiteStatusService.ParseIcs(
                Calendar(Event("DTSTART:20261215T120000Z", "SUMMARY:Reunião")), Now);
            var e = Assert.Single(events);
            Assert.Equal("Reunião", e.Summary);
            Assert.Equal(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero), e.Start);
        }

        [Fact]
        public void ParseIcs_EventoDeDiaInteiro()
        {
            var events = WebsiteStatusService.ParseIcs(
                Calendar(Event("DTSTART;VALUE=DATE:20261216", "SUMMARY:Feriado")), Now);
            var e = Assert.Single(events);
            Assert.Equal(new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.FromHours(-3)), e.Start);
        }

        [Fact]
        public void ParseIcs_SummaryDobradaEEscapada()
        {
            var ics = Calendar(string.Join("\r\n",
                "BEGIN:VEVENT",
                "UID:1",
                "DTSTART:20261215T090000",
                "SUMMARY:Reunião\\, com",
                "  cliente às nove",
                "END:VEVENT"));
            var e = Assert.Single(WebsiteStatusService.ParseIcs(ics, Now));
            Assert.Equal("Reunião, com cliente às nove", e.Summary);
            Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.FromHours(-3)), e.Start);
        }

        [Fact]
        public void ParseIcs_OntemFicaFora_MasHojeCedoEntra()
        {
            // O corte é a meia-noite de hoje, não o relógio: evento de hoje mais cedo ainda vale.
            var ics = Calendar(
                Event("DTSTART:20261213T120000Z", "SUMMARY:Ontem"),
                Event("DTSTART:20261214T010000", "SUMMARY:Cedo hoje"));
            var events = WebsiteStatusService.ParseIcs(ics, Now);
            var e = Assert.Single(events);
            Assert.Equal("Cedo hoje", e.Summary);
        }

        [Fact]
        public void ParseIcs_OrdenaPorInicioMesmoComArquivoInvertido()
        {
            var ics = Calendar(
                Event("DTSTART:20261220T090000Z", "SUMMARY:Dia 20"),
                Event("DTSTART:20261215T090000Z", "SUMMARY:Dia 15"),
                Event("DTSTART:20261217T090000Z", "SUMMARY:Dia 17"));
            var events = WebsiteStatusService.ParseIcs(ics, Now);
            Assert.Equal(new[] { "Dia 15", "Dia 17", "Dia 20" }, events.Select(e => e.Summary).ToArray());
        }

        [Fact]
        public void ParseIcs_TzidIgnoradoComoHorarioFlutuante()
        {
            var events = WebsiteStatusService.ParseIcs(
                Calendar(Event("DTSTART;TZID=America/New_York:20261215T090000", "SUMMARY:Com fuso")), Now);
            var e = Assert.Single(events);
            Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.FromHours(-3)), e.Start);
        }

        [Fact]
        public void ParseIcs_RruleSemanal_ExpandeOcorrenciasFuturas()
        {
            // Segunda e quarta desde 07/12 (segunda), 6 no total: 07, 09, 14, 16, 21, 23.
            // O corte é hoje (14/12): entram as quatro últimas.
            var ics = Calendar(string.Join("\r\n",
                "BEGIN:VEVENT",
                "UID:1",
                "DTSTART:20261207T090000",
                "RRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=6",
                "SUMMARY:Toda segunda e quarta",
                "END:VEVENT"));
            var events = WebsiteStatusService.ParseIcs(ics, Now);
            Assert.Equal(new[] { 14, 16, 21, 23 }, events.Select(e => e.Start.Day).ToArray());
        }

        [Fact]
        public void ParseIcs_RruleDiariaComUntilEExdate()
        {
            // Todo dia de 18 a 20/12, menos o 19, que o EXDATE tira.
            var ics = Calendar(string.Join("\r\n",
                "BEGIN:VEVENT",
                "UID:1",
                "DTSTART:20261218T080000",
                "RRULE:FREQ=DAILY;UNTIL=20261220T235959Z",
                "EXDATE:20261219T080000",
                "SUMMARY:Três dias",
                "END:VEVENT"));
            var events = WebsiteStatusService.ParseIcs(ics, Now);
            Assert.Equal(new[] { 18, 20 }, events.Select(e => e.Start.Day).ToArray());
        }

        [Fact]
        public void ParseIcs_RruleMensalPorDiaDoMes()
        {
            // Dia 15 todo mês desde novembro, 3 no total: 15/11, 15/12, 15/01.
            var ics = Calendar(string.Join("\r\n",
                "BEGIN:VEVENT",
                "UID:1",
                "DTSTART:20261115T100000",
                "RRULE:FREQ=MONTHLY;BYMONTHDAY=15;COUNT=3",
                "SUMMARY:Todo dia 15",
                "END:VEVENT"));
            var events = WebsiteStatusService.ParseIcs(ics, Now);
            Assert.Equal(new[] { (12, 15), (1, 15) },
                events.Select(e => (e.Start.Month, e.Start.Day)).ToArray());
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            public int Calls;
            public HttpStatusCode Status = HttpStatusCode.OK;
            public string Body = "";
            public Exception? Error;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Calls++;
                if (Error != null) return Task.FromException<HttpResponseMessage>(Error);
                return Task.FromResult(new HttpResponseMessage(Status)
                {
                    Content = new StringContent(Body),
                });
            }
        }

        private sealed class FakeFactory(HttpMessageHandler h) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new(h, false);
        }

        [Fact]
        public async Task CheckAsync_NoAr_ComCodigo200()
        {
            var handler = new FakeHandler();
            var svc = new WebsiteStatusService(new FakeFactory(handler));
            var s = await svc.CheckAsync("https://example.com/");
            Assert.True(s.Up);
            Assert.Equal(200, s.Code);
            Assert.Equal(1, handler.Calls);
        }

        [Fact]
        public async Task CheckAsync_Erro500_EstaForaDoArComCodigo()
        {
            var handler = new FakeHandler { Status = HttpStatusCode.ServiceUnavailable };
            var svc = new WebsiteStatusService(new FakeFactory(handler));
            var s = await svc.CheckAsync("https://example.com/");
            Assert.False(s.Up);
            Assert.Equal(503, s.Code);
        }

        [Fact]
        public async Task CheckAsync_SemResposta_EstaForaDoArSemCodigo()
        {
            var handler = new FakeHandler { Error = new HttpRequestException("sem rede") };
            var svc = new WebsiteStatusService(new FakeFactory(handler));
            var s = await svc.CheckAsync("https://example.com/");
            Assert.False(s.Up);
            Assert.Null(s.Code);
        }

        [Fact]
        public async Task CheckAsync_SegundaChamadaDentroDoTtl_UsaCache()
        {
            var handler = new FakeHandler();
            var svc = new WebsiteStatusService(new FakeFactory(handler));
            var first = await svc.CheckAsync("https://example.com/");
            var second = await svc.CheckAsync("https://example.com/");
            Assert.Equal(first, second);
            Assert.Equal(1, handler.Calls);
        }

        [Fact]
        public async Task CheckAsync_UrlInvalida_NaoChamaRede()
        {
            var handler = new FakeHandler();
            var svc = new WebsiteStatusService(new FakeFactory(handler));
            var s = await svc.CheckAsync("não é uma url");
            Assert.False(s.Up);
            Assert.Null(s.Code);
            Assert.Equal(0, s.Ms);
            Assert.Equal(0, handler.Calls);
        }

        [Fact]
        public async Task UpcomingAsync_ProximosEventosETamanhoPedido()
        {
            var now = DateTimeOffset.Now;
            string At(DateTimeOffset at) =>
                "DTSTART:" + at.ToString("yyyyMMddTHHmmss", CultureInfo.InvariantCulture);
            var handler = new FakeHandler
            {
                Body = Calendar(
                    Event(At(now.AddDays(3)), "SUMMARY:Terceiro"),
                    Event(At(now.AddDays(1)), "SUMMARY:Primeiro"),
                    Event(At(now.AddDays(2)), "SUMMARY:Segundo"),
                    Event(At(now.AddDays(4)), "SUMMARY:Quarto")),
            };
            var svc = new WebsiteStatusService(new FakeFactory(handler));

            var events = await svc.UpcomingAsync("https://example.com/agenda.ics", 2);
            Assert.Equal(2, events.Count);
            Assert.Equal("Primeiro", events[0].Summary);
            Assert.Equal("Segundo", events[1].Summary);

            // O texto fica em cache: pedir de novo, com outro tamanho, não baixa de novo.
            var more = await svc.UpcomingAsync("https://example.com/agenda.ics");
            Assert.Equal(3, more.Count);
            Assert.Equal(1, handler.Calls);
        }

        [Fact]
        public async Task UpcomingAsync_404_ExplicaQueNaoRespondeu()
        {
            var handler = new FakeHandler { Status = HttpStatusCode.NotFound };
            var svc = new WebsiteStatusService(new FakeFactory(handler));
            var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(
                () => svc.UpcomingAsync("https://example.com/agenda.ics"));
            Assert.Contains("calendário", ex.Message);
        }
    }
}
