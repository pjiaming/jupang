using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Jupang
{
    internal static partial class Checks
    {
        private sealed class TestHost : IResidentUi
        {
            public event Action<ResidentCommand, BinaryReader> Received;
            internal int State;
            private long gesture;
            public void Start() { }
            public void Send(ResidentEvent kind, int value)
            {
                if (kind == ResidentEvent.State) State = value;
            }

            internal PopupWindow Select(string text, TextAction action = TextAction.Translate)
            {
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write((int)action);
                    writer.Write(0L);
                    writer.Write(++gesture);
                    foreach (double value in new double[] { 80, 120, 140, 120, 80, 100, 60, 20, 80, 100, 60, 20 }) writer.Write(value);
                    writer.Write(text == null ? -1 : text.Length);
                    if (text != null) writer.Write(Encoding.Unicode.GetBytes(text));
                    stream.Position = 0;
                    Received(ResidentCommand.Selection, new BinaryReader(stream));
                    return Application.Current.Windows.OfType<PopupWindow>().Single();
                }
            }
        }

        private static void CheckHost(TestHost host, Response response)
        {
            var first = host.Select("Hello");
            Click(first, "停止翻译");
            Require(response.Sent == 0, "首次绘制期间停止不发送请求");
            Click(first, "置顶卡片");
            Require(host.State == 3, "通知常驻进程卡片已置顶");
            first.Close();
            Layout();
            Require(host.State == 0, "系统关闭置顶窗口后恢复划词");
            var second = host.Select("Hello again");
            Layout();
            Require(first != second && second.IsVisible && response.Sent == 1, "下一次划词使用新窗口");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            var deadline = DateTime.UtcNow.AddSeconds(3);
            timer.Tick += (s, e) =>
            {
                if (!Controls<TextBox>(second).Any(t => t.Text == "译文") && DateTime.UtcNow < deadline) return;
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
            Require(Find<TextBox>(second, "译文").Text == "译文", "卡片显示本次请求的结果");
            Click(second, "展开原文");
            second.SetReadingSize(18);
            Layout();
            Require(response.Sent == 1 && Find<TextBox>(second, "选区原文").Text == "Hello again" &&
                Find<TextBox>(second, "译文").FontSize == 18, "核对原文和放大字号不重复请求模型");
            Click(second, "收起原文");
            host.Select(new string('字', 8001));
            Layout();
            Require(response.Sent == 1 && !Controls<Button>(second).Any(b => AutomationProperties.GetName(b) == "重试"),
                "超长选区隐藏无效重试");
            Require(!Controls<Button>(second).Any(b => AutomationProperties.GetName(b) == "展开原文"), "超长选区不会展示上一段原文");
            host.Select(null, TextAction.Explain);
            Layout();
            Require(response.Sent == 1 && Controls<TextBlock>(second).Any(t => t.Text == SelectionSession.SelectionLimitMessage),
                "原生端省略超长正文时提示缩短选区");
            second.Close();
        }
    }
}
