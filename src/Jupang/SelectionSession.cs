using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jupang
{
    internal enum AnswerStatus { Waiting, Streaming, Complete, Error }
    internal sealed class ExplanationTurn
    {
        public string Question, Text = "", Error;
        public AnswerStatus Status;
        public bool OpenSettings;
        public ExplanationTurn Clone() { return (ExplanationTurn)MemberwiseClone(); }
    }
    internal sealed class Answer
    {
        public TextAction Action;
        public TranslationTarget Target;
        public string Text = "", Error;
        public string RecoveryLabel;
        public AnswerStatus Status;
        public bool OpenSettings;
        public List<ExplanationTurn> Explanation;
        public Answer Clone()
        {
            var answer = (Answer)MemberwiseClone();
            if (Explanation != null) answer.Explanation = Explanation.Select(turn => turn.Clone()).ToList();
            return answer;
        }
    }

    internal sealed class SelectionSession : IDisposable
    {
        internal const int SelectionLimit = 8000;
        internal const string SelectionLimitMessage = "选区超过 8,000 个字符，请缩短后重新划词。";
        internal const int QuestionLimit = 2000;
        internal const string QuestionLimitMessage = "每次追问最多 2,000 个字符，请缩短后发送。";
        private readonly object gate = new object();
        private readonly Dictionary<Tuple<TextAction, TranslationTarget>, Answer> completed = new Dictionary<Tuple<TextAction, TranslationTarget>, Answer>();
        private readonly IModelClient client;
        private readonly List<ExplanationTurn> explanation = new List<ExplanationTurn>();
        private string selection;
        private CancellationTokenSource pending;
        private int version;
        private bool disposed;
        private Answer current;
        private StringBuilder incoming;
        public event Action Changed;
        public SelectionSession(string selection, IModelClient client) { this.selection = selection; this.client = client; }
        public Answer Current
        {
            get
            {
                lock (gate)
                {
                    SnapshotText();
                    return current == null ? null : current.Clone();
                }
            }
        }

        // Materialize the accumulated text only when the UI paints or a request ends.
        private void SnapshotText()
        {
            if (incoming == null || current.Status != AnswerStatus.Streaming || current.Text.Length == incoming.Length) return;
            current.Text = incoming.ToString();
            SyncExplanation();
        }

        public static int CodePointCount(string value)
        {
            int count = 0;
            for (int i = 0; i < value.Length; i++, count++)
                if (char.IsHighSurrogate(value[i]) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) i++;
            return count;
        }

        public Task RunAsync(TextAction action, Connection connection, string key, bool retry = false, TranslationTarget target = TranslationTarget.Automatic)
        {
            return StartRequestAsync(action, connection, key, retry, target, null);
        }

        private Task StartRequestAsync(TextAction action, Connection connection, string key, bool retry, TranslationTarget target, int? regenerateIndex)
        {
            target = action == TextAction.Translate ? target : TranslationTarget.Automatic;
            var cacheKey = Tuple.Create(action, target);
            CancellationTokenSource request;
            int ticket;
            string text;
            bool cached;
            IReadOnlyList<ConversationMessage> history;
            lock (gate)
            {
                if (regenerateIndex.HasValue)
                {
                    if (disposed || current == null || current.Action != TextAction.Explain)
                        throw new InvalidOperationException("请先打开当前选区的解释。");
                    if (current.Status == AnswerStatus.Waiting || current.Status == AnswerStatus.Streaming)
                        throw new InvalidOperationException("请先等待回答完成，或停止后再重新生成。");
                    int index = regenerateIndex.Value;
                    if (index < 0 || index >= explanation.Count) throw new ArgumentOutOfRangeException("index");
                    explanation.RemoveRange(index + 1, explanation.Count - index - 1);
                }
                if (disposed) return Task.CompletedTask;
                if (!retry && current != null && current.Action == action && current.Target == target && (current.Status == AnswerStatus.Waiting || current.Status == AnswerStatus.Streaming || current.Status == AnswerStatus.Complete)) return Task.CompletedTask;
                if (retry && current != null && current.Action == action && current.Target == target && (current.Status == AnswerStatus.Waiting || current.Status == AnswerStatus.Streaming)) return Task.CompletedTask;
                if (retry && action == TextAction.Translate) completed.Remove(cacheKey);
                CancelPending();
                ticket = ++version;
                if (action == TextAction.Explain)
                {
                    cached = !retry && explanation.Count > 0;
                    if (explanation.Count == 0) explanation.Add(new ExplanationTurn());
                    var last = explanation[explanation.Count - 1];
                    current = new Answer { Action = action, Target = target, Text = cached ? last.Text : "", Error = cached ? last.Error : null,
                        Status = cached ? last.Status : AnswerStatus.Waiting, OpenSettings = cached && last.OpenSettings, Explanation = explanation };
                    SyncExplanation();
                }
                else
                {
                    cached = !retry && completed.TryGetValue(cacheKey, out current);
                    if (!cached) current = new Answer { Action = action, Target = target, Status = AnswerStatus.Waiting };
                }
                text = selection;
                history = action == TextAction.Explain ? ExplanationHistory() : null;
                if (!cached && CodePointCount(text) > SelectionLimit)
                {
                    current.Status = AnswerStatus.Error;
                    current.Error = SelectionLimitMessage;
                    current.RecoveryLabel = "";
                    SyncExplanation();
                    cached = true;
                }
                request = pending = cached ? null : new CancellationTokenSource();
            }
            Notify();
            if (cached) return Task.CompletedTask;
            return ReceiveAsync(connection, key, text, action, target, history, request, ticket);
        }

        public Task AskAsync(string question, Connection connection, string key)
        {
            question = (question ?? "").Trim();
            if (question.Length == 0) throw new ArgumentException("请先输入想继续了解的问题。");
            if (CodePointCount(question) > QuestionLimit) throw new ArgumentException(QuestionLimitMessage);
            CancellationTokenSource request;
            IReadOnlyList<ConversationMessage> history;
            int ticket;
            string text;
            lock (gate)
            {
                if (disposed || current == null || current.Action != TextAction.Explain || explanation.Count == 0 || explanation[explanation.Count - 1].Status != AnswerStatus.Complete)
                    throw new InvalidOperationException("请等待回答完成；未完整的回答可先重试。");
                int length = CodePointCount(selection) + CodePointCount(question) + explanation.Sum(turn => CodePointCount(turn.Text) + CodePointCount(turn.Question ?? ""));
                if (length > 64000) throw new ArgumentException("本次对话已达到长度上限，请关闭卡片后重新划词。");
                explanation.Add(new ExplanationTurn { Question = question, Status = AnswerStatus.Waiting });
                current = new Answer { Action = TextAction.Explain, Status = AnswerStatus.Waiting, Explanation = explanation };
                history = ExplanationHistory();
                ticket = ++version;
                request = pending = new CancellationTokenSource();
                text = selection;
            }
            Notify();
            return ReceiveAsync(connection, key, text, TextAction.Explain, TranslationTarget.Automatic, history, request, ticket);
        }

        public Task RegenerateExplanationAsync(int index, Connection connection, string key)
        {
            return StartRequestAsync(TextAction.Explain, connection, key, true, TranslationTarget.Automatic, index);
        }

        private IReadOnlyList<ConversationMessage> ExplanationHistory()
        {
            var history = new List<ConversationMessage>();
            for (int i = 0; i < explanation.Count; i++)
            {
                var turn = explanation[i];
                if (turn.Question != null) history.Add(new ConversationMessage(true, turn.Question));
                if (i < explanation.Count - 1) history.Add(new ConversationMessage(false, turn.Text));
            }
            return history;
        }

        private async Task ReceiveAsync(Connection connection, string key, string text, TextAction action, TranslationTarget target,
            IReadOnlyList<ConversationMessage> history, CancellationTokenSource request, int ticket)
        {
            try
            {
                await client.StreamAsync(connection, key, text, action, chunk =>
                {
                    lock (gate)
                    {
                        if (disposed || version != ticket || request.IsCancellationRequested) return Task.CompletedTask;
                        if (incoming == null) incoming = new StringBuilder();
                        if (chunk.Length > 200000 - incoming.Length) throw new ModelException("结果过长，已停止接收。请缩短选区后重试。");
                        incoming.Append(chunk);
                        if (current.Status == AnswerStatus.Waiting && string.IsNullOrWhiteSpace(chunk)) return Task.CompletedTask;
                        current.Status = AnswerStatus.Streaming;
                    }
                    Notify();
                    return Task.CompletedTask;
                }, request.Token, target, history);
                lock (gate)
                {
                    if (disposed || version != ticket || request.IsCancellationRequested) return;
                    SnapshotText();
                    incoming = null;
                    if (current.Text.Length == 0) throw new ModelException("模型没有返回可见正文，请重试或检查模型设置。");
                    current.Status = AnswerStatus.Complete;
                    SyncExplanation();
                    if (action == TextAction.Translate) completed[Tuple.Create(action, target)] = current.Clone();
                }
                Notify();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (OperationCanceledException) { Fail(ticket, "等待响应超时，请重试。", false); }
            catch (ModelException error) { Fail(ticket, error.Message, error.OpenSettings); }
            catch (Exception error) when (error is System.Net.Http.HttpRequestException || error is System.IO.IOException)
            { Fail(ticket, "连接已中断，请检查网络后重试。", false); }
            finally
            {
                lock (gate) { if (pending == request) pending = null; }
                request.Dispose();
            }
        }

        private void SyncExplanation()
        {
            if (current == null || current.Action != TextAction.Explain || explanation.Count == 0) return;
            var last = explanation[explanation.Count - 1];
            last.Text = current.Text;
            last.Error = current.Error;
            last.Status = current.Status;
            last.OpenSettings = current.OpenSettings;
        }

        private void CancelPending()
        {
            if (pending == null) return;
            var request = pending;
            pending = null;
            version++;
            SnapshotText();
            incoming = null;
            if (current != null && (current.Status == AnswerStatus.Waiting || current.Status == AnswerStatus.Streaming))
            {
                current.Status = AnswerStatus.Error;
                current.Error = StoppedMessage(current.Action);
                SyncExplanation();
            }
            request.Cancel();
        }

        internal static string StoppedMessage(TextAction action)
        {
            return action == TextAction.Translate ? "翻译已停止，可重试。" : "回答已停止，可重试。";
        }

        public void Stop()
        {
            lock (gate)
            {
                if (disposed || current == null || pending == null) return;
                CancelPending();
            }
            Notify();
        }

        private void Fail(int ticket, string message, bool settings)
        {
            lock (gate)
            {
                if (disposed || ticket != version) return;
                SnapshotText();
                incoming = null;
                current.Status = AnswerStatus.Error;
                current.Error = current.Text.Length == 0 ? message : "结果未完整接收。" + message;
                current.OpenSettings = settings;
                SyncExplanation();
            }
            Notify();
        }
        private void Notify() { var handler = Changed; if (handler != null) handler(); }
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                version++;
                if (pending != null) pending.Cancel();
                pending = null;
                selection = null;
                current = null;
                incoming = null;
                completed.Clear();
                explanation.Clear();
                Changed = null;
            }
        }
    }
}
