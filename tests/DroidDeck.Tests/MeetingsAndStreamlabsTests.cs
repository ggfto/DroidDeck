using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using DroidDeck.Actions;
using DroidDeck.Hubs;
using DroidDeck.Integrations;
using DroidDeck.Models;
using DroidDeck.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DroidDeck.Tests
{
    public class MeetingsAndStreamlabsTests
    {
        private sealed class FakeActivator : IAppActivator
        {
            public string? ActivatedWindow { get; private set; }
            public string? SentKeys { get; private set; }
            public void ActivateWindow(string? name) => ActivatedWindow = name;
            public void SendKeys(string keys) => SentKeys = keys;
            public void LaunchApp(string path, string? arguments = null) { }
        }

        [Fact]
        public void TeamsIntegration_MontaUriEInterpretaEstadoETokenRefresh()
        {
            var uriNoToken = TeamsIntegration.BuildUri(8124, null);
            Assert.Equal("ws://127.0.0.1:8124/?protocol-version=2.0.0&manufacturer=DroidDeck&device=PC&app=DroidDeck&app-version=1.0.0", uriNoToken.ToString());

            var uriWithToken = TeamsIntegration.BuildUri(8124, "abc+123");
            Assert.Contains("token=abc%2B123", uriWithToken.ToString());

            var msg = JsonNode.Parse("""
            {
              "tokenRefresh": "new-tok-999",
              "meetingUpdate": {
                "meetingState": {
                  "isInMeeting": true,
                  "isMuted": true,
                  "isCameraOn": false,
                  "isHandRaised": true,
                  "isRecordingOn": false,
                  "isBackgroundBlurred": true,
                  "isSharing": false
                }
              }
            }
            """);

            var (state, token) = TeamsIntegration.ParseMessage(msg);
            Assert.Equal("new-tok-999", token);
            Assert.NotNull(state);
            Assert.True(state!.InMeeting);
            Assert.True(state.Muted);
            Assert.False(state.CameraOn);
            Assert.True(state.HandRaised);
            Assert.True(state.BackgroundBlurred);
        }

        [Fact]
        public async Task MeetingProvider_ZoomEMeetAtivamJanelaEEnviamAtalhosFixos()
        {
            var activator = new FakeActivator();
            var provider = new MeetingProvider(null!, activator);

            static ActionContext Ctx(Dictionary<string, string> p) =>
                new(new DeckAction { Type = "meeting", Parameters = p }, null, (_, _) => Task.CompletedTask);

            await provider.ExecuteAsync(Ctx(new Dictionary<string, string>
            {
                ["app"] = "zoom",
                ["operation"] = "toggle_mute",
            }));
            Assert.Equal("Zoom", activator.ActivatedWindow);
            Assert.Equal("%a", activator.SentKeys);

            await provider.ExecuteAsync(Ctx(new Dictionary<string, string>
            {
                ["app"] = "meet",
                ["operation"] = "toggle_video",
            }));
            Assert.Equal("Meet", activator.ActivatedWindow);
            Assert.Equal("^e", activator.SentKeys);

            // Operacao exclusiva do Teams falha com erro claro no Zoom/Meet.
            Assert.ThrowsAny<InvalidOperationException>(() => MeetingProvider.ZoomShortcutFor("toggle_blur"));
            Assert.ThrowsAny<InvalidOperationException>(() => MeetingProvider.MeetShortcutFor("react"));
        }

        [Fact]
        public void StreamlabsIntegration_ParseiaUriCenasEFontesDeAudio()
        {
            Assert.Equal("ws://127.0.0.1:59650/api/websocket", StreamlabsIntegration.BuildWebSocketUri(null).ToString());
            Assert.Equal("ws://192.168.1.20:59650/api/websocket", StreamlabsIntegration.BuildWebSocketUri("192.168.1.20").ToString());
            Assert.Equal("ws://192.168.1.20:60000/api/websocket", StreamlabsIntegration.BuildWebSocketUri("192.168.1.20:60000").ToString());

            var scenesJson = JsonNode.Parse("""
            [
              { "id": "scene_1", "name": "Principal" },
              { "id": "scene_2", "name": "Conversa" }
            ]
            """);
            var scenes = StreamlabsIntegration.ParseScenes(scenesJson);
            Assert.Equal(2, scenes.Count);
            Assert.Equal("Principal", scenes[0].Name);

            var audioJson = JsonNode.Parse("""
            [
              { "sourceId": "mic_1", "name": "Microfone", "muted": true },
              { "sourceId": "desk_1", "name": "Desktop Audio", "muted": false }
            ]
            """);
            var sources = StreamlabsIntegration.ParseAudioSources(audioJson);
            Assert.Equal(2, sources.Count);
            Assert.True(sources[0].Muted);
            Assert.False(sources[1].Muted);
        }
    }
}
