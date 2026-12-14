using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;

namespace DroidDeck.Actions.Providers
{
    /// <summary>
    /// Encerra um processo do PC pelo pid (escolhido da lista de GET /api/system/processes).
    /// Encerrar processo executa ordem no PC, então o tipo é privilegiado (ActionPolicy):
    /// só nasce ou muda pelo configurador do próprio PC; o celular só aperta o botão pronto.
    /// </summary>
    public class ProcessProvider : IActionProvider
    {
        public string Type => "process";

        public ActionSchema Describe() => new()
        {
            Type = Type,
            Title = "Processos",
            Icon = "close",
            Category = "Sistema",
            Fields =
            {
                ActionField.Select("operation", "O que fazer",
                    ("kill", "Encerrar processo")),
                ActionField.Dynamic("process", "Processo", "/api/system/processes", allowCustom: false),
            },
        };

        public Task ExecuteAsync(ActionContext ctx)
        {
            // Operation("kill"): botão antigo ou sem o campo vale como "encerrar".
            if (ctx.Operation("kill") != "kill")
                return Task.CompletedTask;

            if (!int.TryParse(ctx.Get("process")?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
                throw new InvalidOperationException("Escolha o processo.");

            Process process;
            try
            {
                process = Process.GetProcessById(pid);
            }
            catch (ArgumentException)
            {
                return Task.CompletedTask; // já fechou: nada a encerrar
            }

            using (process)
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    throw new InvalidOperationException($"Não consegui encerrar o processo {pid}.");
                }
            }
            return Task.CompletedTask;
        }
    }
}
