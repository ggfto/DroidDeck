using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Processos do PC pros campos dinâmicos do editor (ex.: a ação "process" de encerrar).
    /// Lista só os 30 que mais usam memória; nome, pid e uso não são segredo de quem já
    /// tem a chave, e criar a ação que encerra continua restrito ao configurador do PC
    /// (ver ActionPolicy).
    /// </summary>
    [ApiController]
    [Route("api/system")]
    public class SystemController : ControllerBase
    {
        private readonly IHubContext<DeckHub>? _hub;

        public SystemController(IHubContext<DeckHub>? hub = null) => _hub = hub;

        /// <summary>
        /// Pede ao PC (Velopack) para checar atualizações agora — chamado quando o celular
        /// verifica ou encontra uma versão nova, mantendo PC e Android sincronizados.
        /// </summary>
        [HttpPost("check-updates")]
        public async Task<IActionResult> CheckUpdates()
        {
            var version = await Program.Updater.CheckAndDownloadAsync();
            if (!string.IsNullOrEmpty(version) && _hub != null)
            {
                try { await _hub.Clients.All.SendAsync("ReceiveUpdateAvailable", new { version }); }
                catch { }
            }
            return Ok(new
            {
                available = !string.IsNullOrEmpty(version),
                version,
                installed = Program.Updater.IsInstalled,
            });
        }

        [HttpGet("processes")]
        public IActionResult Processes()
        {
            // Coleta primeiro (ordenando pela memória bruta) e só projeta no fim: o objeto
            // devolvido precisa dos campos do endpoint e, pro select dinâmico do editor,
            // de value/label no formato das outras opções (ver FieldOption no app).
            var collected = new List<(int Pid, string Name, long WorkingSet, double CpuSeconds)>();
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var pid = process.Id;
                    if (pid <= 0) continue; // fora o processo "Idle" (pid 0)
                    collected.Add((pid, process.ProcessName, process.WorkingSet64, process.TotalProcessorTime.TotalSeconds));
                }
                catch
                {
                    // Processo encerrando ou sem acesso: pula este e segue pros outros.
                }
                finally
                {
                    try { process.Dispose(); } catch { }
                }
            }

            var top = collected
                .OrderByDescending(p => p.WorkingSet)
                .Take(30)
                .Select(p => new
                {
                    pid = p.Pid,
                    name = p.Name,
                    memMb = Math.Round(p.WorkingSet / (1024d * 1024d), 1),
                    cpuSeconds = Math.Round(p.CpuSeconds, 1),
                    value = p.Pid.ToString(CultureInfo.InvariantCulture),
                    label = $"{p.Name} ({p.Pid}) · {Math.Round(p.WorkingSet / (1024d * 1024d), 1).ToString(CultureInfo.InvariantCulture)} MB",
                })
                .ToList();

            return Ok(top);
        }
    }
}
