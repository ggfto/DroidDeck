using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DroidDeck.Controllers;
using DroidDeck.Services;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace DroidDeck.Tests
{
    public class SystemDepthTests
    {
        [Fact]
        public void PushHistory_AdicionaECortaEm60()
        {
            var history = new List<double>();

            SystemMonitorService.PushHistory(history, 1);
            Assert.Equal(new[] { 1d }, history);

            for (var value = 2; value <= 70; value++)
                SystemMonitorService.PushHistory(history, value);

            // 70 amostras no total: as 10 primeiras (1..10) saem pelo início, sobra 11..70.
            Assert.Equal(60, history.Count);
            Assert.Equal(11, history[0]);
            Assert.Equal(70, history[^1]);
        }

        [Fact]
        public void Processes_DevolveOkComPidsValidos()
        {
            var controller = new SystemController();

            var result = Assert.IsType<OkObjectResult>(controller.Processes());

            var items = Assert.IsAssignableFrom<IEnumerable>(result.Value)
                .Cast<object>()
                .ToList();
            Assert.NotEmpty(items);
            Assert.True(items.Count <= 30);
            foreach (var item in items)
            {
                var pid = (int)item.GetType().GetProperty("pid")!.GetValue(item)!;
                Assert.True(pid > 0);
            }
        }
    }
}
