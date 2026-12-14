using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jupang
{
    internal static partial class Checks
    {
        private sealed class Response : HttpMessageHandler
        {
            internal string Data, Type = "text/event-stream";
            internal int Sent;
            internal HttpStatusCode Status = HttpStatusCode.OK;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Sent++;
                return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Data, Encoding.UTF8, Type) });
            }
        }

        // Deliberately allow callbacks after cancellation to simulate delayed network reads.
        private sealed class Request
        {
            internal Func<string, Task> Write;
            internal CancellationToken Token;
            internal IReadOnlyList<ConversationMessage> History;
            internal readonly TaskCompletionSource<bool> End = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        private sealed class Replies : IModelClient
        {
            internal readonly List<Request> Sent = new List<Request>();
            internal Request Last { get { return Sent.Last(); } }
            public Task StreamAsync(Connection connection, string key, string selection, TextAction action,
                Func<string, Task> onText, CancellationToken cancellation, TranslationTarget target, IReadOnlyList<ConversationMessage> history)
            {
                Sent.Add(new Request { Write = onText, Token = cancellation, History = history });
                return Last.End.Task;
            }
        }

        private static Connection Example(string name = "测试")
        {
            return new Connection { Name = name, Provider = Provider.Custom, BaseAddress = "https://example.invalid/v1", Model = "example" };
        }

        private static async Task CheckModels()
        {
            var connection = Example();
            var response = new Response { Data = "data: {\"choices\":[{\"delta\":{\"content\":\"译文\"}}]}\n\ndata: [DONE]\n\n" };
            using (var client = new ModelClient(response))
            using (var session = new SelectionSession("example", client))
            {
                await session.RunAsync(TextAction.Translate, connection, "test");
                Require(session.Current.Status == AnswerStatus.Complete && session.Current.Text == "译文", "读取流式译文");
                response.Type = "application/json";
                response.Data = "\r\n: keep-alive\r\n\r\n" + response.Data;
                await session.RunAsync(TextAction.Translate, connection, "test", true);
                Require(session.Current.Text == "译文" && session.Current.Status == AnswerStatus.Complete, "识别错误标注为 JSON 的流");
                response.Type = "text/event-stream";
                response.Data = "  {\n \"choices\":[{\"message\":{\"content\":\"整段回复\"}}]\n}";
                await session.RunAsync(TextAction.Translate, connection, "test", true);
                Require(session.Current.Text == "整段回复" && session.Current.Status == AnswerStatus.Complete, "兼容直接返回 JSON 的服务");
                response.Data = "data: {\"choices\":[{\"delta\":{\"content\":\"还没说完\"}}]}\n\n";
                await session.RunAsync(TextAction.Explain, connection, "test");
                Require(session.Current.Status == AnswerStatus.Error && session.Current.Text == "还没说完", "保留中断前的内容");
                response.Type = "application/json";
                foreach (string data in new[] { "{}", "not JSON", "{\"choices\":[{\"message\":{\"content\":\" \\n\"}}]}" })
                {
                    response.Data = data;
                    await session.RunAsync(TextAction.Translate, connection, "test", true);
                    Require(session.Current.Status == AnswerStatus.Error && session.Current.Text == "", "空回复或格式错误时允许恢复");
                }
                response.Status = HttpStatusCode.Unauthorized;
                await session.RunAsync(TextAction.Translate, connection, "test", true);
                Require(session.Current.OpenSettings, "连接配置错误时提供设置入口");
                response.Status = HttpStatusCode.OK;
                response.Type = "text/event-stream";
                var gemini = new Connection { Provider = Provider.Gemini, Model = "models/gemini-example" };
                gemini.Validate();
                Require(gemini.Model == "gemini-example", "Gemini 接受带 models/ 前缀的模型名");
                response.Data = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"thought\":true,\"text\":\"忽略\"},{\"text\":\"答案\"}]},\"finishReason\":\"STOP\"}]}\n\n";
                await session.RunAsync(TextAction.Translate, gemini, "test", true);
                Require(session.Current.Text == "答案" && session.Current.Status == AnswerStatus.Complete, "Gemini 只展示正文");
                var claude = new Connection { Provider = Provider.Anthropic, Model = "example" };
                claude.Validate();
                response.Data = "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\ndata: \"delta\":{\"type\":\"text_delta\",\"text\":\"正文\"}}\n\n" +
                    "event: message_stop\ndata: {\"type\":\"message_stop\"}";
                await session.RunAsync(TextAction.Translate, claude, "test", true);
                Require(session.Current.Text == "正文" && session.Current.Status == AnswerStatus.Complete, "Claude 多行事件与末尾无空行");
            }

            var client2 = new Replies();
            using (var session = new SelectionSession("example", client2))
            {
                var first = session.RunAsync(TextAction.Translate, connection, "test");
                var old = client2.Last;
                await old.Write("第一段");
                var snapshot = session.Current;
                await old.Write("，第二段");
                session.Stop();
                Require(snapshot.Text == "第一段" && session.Current.Text == "第一段，第二段" && old.Token.IsCancellationRequested,
                    "停止时保留尚未刷新的内容");
                var retry = session.RunAsync(TextAction.Translate, connection, "test", true);
                await old.Write("迟到的内容");
                old.End.SetResult(true);
                await first;
                await client2.Last.Write("新译文");
                client2.Last.End.SetResult(true);
                await retry;
                Require(session.Current.Text == "新译文", "重新生成后忽略旧请求");
                var explain = session.RunAsync(TextAction.Explain, connection, "test");
                await client2.Last.Write("解释");
                client2.Last.End.SetResult(true);
                await explain;
                var next = session.AskAsync("例子？", connection, "test");
                Require(client2.Last.History.Select(m => m.Text).SequenceEqual(new[] { "解释", "例子？" }), "追问上下文");
                await client2.Last.Write("例");
                var turn = client2.Last;
                await session.RunAsync(TextAction.Translate, connection, "test");
                Require(client2.Sent.Count == 4 && session.Current.Text == "新译文" && turn.Token.IsCancellationRequested, "切回翻译复用缓存");
                turn.End.SetResult(true);
                await next;
                await session.RunAsync(TextAction.Explain, connection, "test");
                Require(session.Current.Explanation.Count == 2 && session.Current.Explanation.Last().Text == "例" &&
                    session.Current.Status == AnswerStatus.Error, "切回解释保留停止的追问");
                var again = session.RegenerateExplanationAsync(0, connection, "test");
                Require(client2.Last.History.Count == 0 && session.Current.Explanation.Count == 1, "重新生成首答不夹带后续对话");
                await client2.Last.Write("新解释");
                client2.Last.End.SetResult(true);
                await again;
                Require(session.Current.Explanation.Single().Text == "新解释", "重新生成完成");
            }
            using (var session = new SelectionSession(new string('字', 8001), client2))
            {
                int requests = client2.Sent.Count;
                await session.RunAsync(TextAction.Explain, connection, "test");
                Require(session.Current.Status == AnswerStatus.Error && requests == client2.Sent.Count, "超长选区不发请求");
                Require(SelectionSession.CodePointCount("a😀文") == 3, "正确计算非 BMP 字符");
            }
        }
    }
}
