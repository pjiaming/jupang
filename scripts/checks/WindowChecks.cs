using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jupang
{
    internal static partial class Checks
    {
        private static int count;

        [STAThread]
        private static int Main()
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                CheckModels().GetAwaiter().GetResult();
                Ui.ConfigureRendering();
                var memory = new MemoryStore();
                var store = new ConnectionStore(memory, memory);
                store.Save(Example(), "example");
                var response = new Response { Type = "application/json", Data = "{\"choices\":[{\"message\":{\"content\":\"译文\"}}]}" };
                var host = new TestHost();
                var app = new JupangApplication(store, new ModelClient(response)) { Resident = host };
                Layout();
                var style = new Style(typeof(Window), (Style)app.Resources[typeof(Window)]);
                style.Setters.Add(new Setter(UIElement.OpacityProperty, 0.0));
                app.Resources[typeof(Window)] = style;
                CheckAppearance();
                CheckSetup();
                CheckSettings();
                CheckCard();
                CheckReadingPreferences();
                CheckReadingPlacement();
                CheckHost(host, response);
                app.Shutdown();
                Console.WriteLine("通过 {0} 项离线检查。", count);
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        private static void Require(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
            count++;
        }

        private sealed class MemoryStore : IConfigurationFile, ICredentialStore
        {
            private ConnectionConfiguration config = new ConnectionConfiguration();
            private readonly Dictionary<string, string> values = new Dictionary<string, string>();
            internal bool FailSave;
            public ConnectionConfiguration Load() { return config; }
            public void Save(ConnectionConfiguration next)
            {
                if (FailSave) throw new IOException();
                config = next;
            }
            public string Read(string target) { return Exists(target) ? values[target] : null; }
            public bool Exists(string target) { return values.ContainsKey(target); }
            public void Write(string target, string value) { values[target] = value; }
            public void Delete(string target) { values.Remove(target); }
        }

        private static void Layout()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        private static IEnumerable<T> Controls<T>(DependencyObject root) where T : FrameworkElement
        {
            var element = root as FrameworkElement;
            if (element != null && !element.IsVisible) yield break;
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in Controls<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private static T Find<T>(Window window, string name) where T : FrameworkElement
        {
            return Controls<T>(window).Single(c => AutomationProperties.GetName(c) == name);
        }

        private static void Click(Window window, string name)
        {
            var button = Find<Button>(window, name);
            if (!button.IsEnabled) throw new InvalidOperationException(name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
        }

        private static void Escape(FrameworkElement element)
        {
            element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(element), 0, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Layout();
        }

        private static void CheckSettings()
        {
            var memory = new MemoryStore();
            var store = new ConnectionStore(memory, memory);
            foreach (var name in new[] { "A", "B", "C", "D", "E" }) store.Save(Example(name), "example");
            memory.FailSave = true;
            try { store.Save(store.Configuration.Active, "temporary"); }
            catch (IOException) { }
            Require(store.ReadActiveKey() == "example", "保存失败时回滚连接");
            memory.FailSave = false;
            var window = new SettingsWindow(store, true) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            bool? modelChanged = null;
            window.ConnectionChanged += changed => modelChanged = changed;
            Require(store.ReadKey(store.Configuration.Active, " example ") == "example", "测试前移除首尾空格");
            window.Show();
            Layout();
            window.MaxHeight = 540;
            Layout();
            var search = Find<TextBox>(window, "搜索模型");
            var existing = Find<Button>(window, "编辑 D");
            search.Text = "no matches";
            Layout();
            Require(Controls<TextBlock>(window).Any(t => t.Text == "没有匹配的模型"), "搜索空结果提示");
            search.Text = "EXAMPLE.INVALID";
            Layout();
            Require(Find<Button>(window, "编辑 D") == existing, "搜索地址时复用模型卡片");
            Escape(search);
            Require(search.Text == "" && window.IsVisible, "Esc 先清空搜索");
            Click(window, "删除 D");
            var list = Find<ScrollViewer>(window, "已保存的模型");
            var confirm = Find<Button>(window, "确认删除 D");
            Require(confirm.TranslatePoint(new Point(0, confirm.ActualHeight), list).Y <= list.ActualHeight + 1,
                "列表底部的删除确认可见");
            Require(confirm.TranslatePoint(new Point(0, confirm.ActualHeight), window).Y <= window.ActualHeight, "窗口缩小后确认区域仍可见");
            Escape(window);
            Require(window.IsVisible && store.Configuration.Connections.Count == 5, "Esc 取消删除");
            Click(window, "编辑 E");
            var field = Find<TextBox>(window, "名称");
            field.Text = "D";
            Click(window, "保存修改");
            Require(AutomationProperties.GetItemStatus(field).Contains("同名") && store.Configuration.Active.Name == "E",
                "同名错误标记在名称旁，原连接不变");
            Find<TextBox>(window, "模型 ID").Text = "example ";
            Require(AutomationProperties.GetItemStatus(field).Contains("同名"), "修改无关输入不会清除名称错误");
            field.Text = "正在编辑";
            Require(string.IsNullOrEmpty(AutomationProperties.GetItemStatus(field)), "修改名称后清除错误");
            Click(window, "连接设置");
            Require(field.Text == "正在编辑", "重复点击当前页面保留编辑内容");
            var provider = Find<ComboBox>(window, "服务商");
            provider.IsDropDownOpen = true;
            Layout();
            Escape(provider);
            Require(window.IsVisible && !provider.IsDropDownOpen, "Esc 收起服务商列表");
            Click(window, "新增连接");
            Require(field.Text == "", "新增连接使用独立草稿");
            field.Text = "新连接";
            Click(window, "模型管理");
            Click(window, "编辑 E");
            Require(field.Text == "正在编辑", "恢复原连接草稿");
            window.ShowError("内容有误，请修改后重试。");
            Layout();
            var save = Find<Button>(window, "保存修改");
            Require(save.TranslatePoint(new Point(0, save.ActualHeight), window).Y <= window.ActualHeight, "小屏下保存按钮可见");
            Click(window, "保存修改");
            Require(store.Configuration.Active.Name == "正在编辑", "继续保存原连接");
            Require(modelChanged == false, "仅修改名称时保留当前问答");
            Click(window, "使用 A");
            Require(modelChanged == true, "真正更换连接时清除先前问答");
            Click(window, "新增连接");
            Require(field.Text == "新连接", "编辑和保存已有连接不覆盖新增草稿");
            window.Close();
        }

        private static void CheckCard()
        {
            var point = new Point(100, 120);
            var selection = new SelectionSnapshot { Release = point, Start = point, Text = "Hello", Anchor = new Rect(80, 100, 60, 20), Gesture = 1, SourceWindow = IntPtr.Zero };
            var popup = new PopupWindow { Opacity = 0 };
            popup.ShowSelection(selection);
            bool stopped = false;
            popup.StopRequested += () => stopped = true;
            popup.Render(new Answer { Action = TextAction.Translate, Status = AnswerStatus.Waiting });
            Click(popup, "停止翻译");
            Require(stopped, "可以停止翻译");
            var answer = new Answer { Action = TextAction.Translate, Status = AnswerStatus.Complete, Text = new string('文', 2500) };
            popup.Render(answer);
            Layout();
            var scroll = Controls<ScrollViewer>(popup).First();
            Require(scroll.ScrollableHeight > 100 && scroll.VerticalOffset == 0, "长译文从首行开始");
            var copy = Find<Button>(popup, "复制");
            Require(copy.TranslatePoint(new Point(0, copy.ActualHeight), popup).Y <= popup.ActualHeight, "长译文首次显示时操作栏可见");
            var text = Find<TextBox>(popup, "译文");
            Click(popup, "展开原文");
            var original = Find<TextBox>(popup, "选区原文");
            Require(original.IsReadOnly && original.Text == selection.Text && text.Text == answer.Text, "原文与译文可以同时阅读");
            Require(Find<Button>(popup, "复制原文").IsEnabled, "展开原文可以单独复制");
            Escape(popup);
            Require(popup.IsVisible && !original.IsVisible, "Esc 优先收起原文");
            text.Select(4, 10);
            var inner = Controls<ScrollViewer>(text).Single();
            inner.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.MouseWheelEvent });
            Layout();
            Require(scroll.VerticalOffset > 0, "正文上滚轮仍可滚动卡片");
            var offset = scroll.VerticalOffset;
            answer.Text += "再来一段";
            popup.Render(answer);
            Layout();
            Require(text.IsReadOnly && text.SelectionStart == 4 && text.SelectionLength == 10 && ApplicationCommands.Copy.CanExecute(null, text),
                "增量更新不打断局部复制");
            Require(scroll.VerticalOffset == offset, "增量更新不打断阅读");
            CheckReadingMenu(popup, text, scroll);
            scroll.ScrollToVerticalOffset(offset);
            Layout();
            Click(popup, "展开原文");
            Click(popup, "收起原文");
            Require(scroll.VerticalOffset == offset, "核对原文后保留译文阅读位置");
            popup.Render(new Answer { Action = TextAction.Translate, Target = TranslationTarget.French, Text = "bonjour", Status = AnswerStatus.Complete });
            Layout();
            Require(text.SelectionLength == 0 && text.Text == "bonjour", "新译文清除旧选中范围");
            popup.Render(answer);
            Layout();
            scroll.ScrollToVerticalOffset(100);
            Layout();
            popup.Render(new Answer { Action = TextAction.Explain, Status = AnswerStatus.Complete, Text = "解释" });
            Layout();
            popup.Render(answer);
            Layout();
            Require(Math.Abs(scroll.VerticalOffset - 100) < 1, "切回译文保留阅读位置");
            selection.Exclusion = NativeMethods.WorkArea(point);
            popup.Render(answer);
            Layout();
            Require(scroll.ViewportHeight >= 44, "大选区仍可阅读正文");
            var language = Find<ComboBox>(popup, "翻译目标语言");
            int changes = 0;
            popup.TranslationTargetRequested += target => changes++;
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
            offset = scroll.VerticalOffset;
            language.RaiseEvent(wheel);
            Layout();
            Require(wheel.Handled && changes == 0 && scroll.VerticalOffset > offset, "语言框滚轮滚动译文且不发起翻译");
            language.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(language), 0, Key.Down)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Layout();
            Require(language.IsDropDownOpen && changes == 0, "方向键先打开目标语言列表");
            language.SelectedIndex = 2;
            language.SelectedIndex = 3;
            Layout();
            Require(changes == 0, "浏览语言时不逐项请求");
            Escape(language);
            Require(popup.IsVisible && !language.IsDropDownOpen && language.SelectedIndex == 0 && changes == 0, "Esc 取消语言选择");
            language.IsDropDownOpen = true;
            Layout();
            language.SelectedIndex = 2;
            language.IsDropDownOpen = false;
            Layout();
            Require(changes == 1 && popup.TargetLanguage == TranslationTarget.English, "确认选择后只翻译一次");
            int sends = 0, retries = 0;
            popup.QuestionSubmitted += value => sends++;
            popup.RetryRequested += () => retries++;
            popup.Render(new Answer { Status = AnswerStatus.Streaming, Text = "Hello" });
            var stopTranslation = Find<Button>(popup, "停止翻译");
            popup.Render(new Answer { Status = AnswerStatus.Complete, Text = "Hello" });
            stopTranslation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(retries == 0 && !stopTranslation.IsVisible, "翻译结束时停止操作不会发起重试");
            popup.Render(new Answer { Action = TextAction.Explain, Status = AnswerStatus.Waiting });
            var stop = Find<Button>(popup, "停止");
            Find<TextBox>(popup, "继续追问").Text = "草稿";
            popup.Render(new Answer { Action = TextAction.Explain, Status = AnswerStatus.Complete, Text = "解释" });
            var question = Find<TextBox>(popup, "继续追问");
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(sends == 0 && question.Text == "草稿" && !stop.IsVisible && Find<Button>(popup, "发送").IsEnabled,
                "停止与发送独立，回答完成后不误发草稿");
            question.Text = new string('问', 2001);
            Layout();
            Require(!Find<Button>(popup, "发送").IsEnabled && Controls<TextBlock>(popup).Any(t => t.Text == SelectionSession.QuestionLimitMessage),
                "超长追问在发送前提示");
            question.Text = new string('问', 1999) + "😀";
            Layout();
            Require(Find<Button>(popup, "发送").IsEnabled, "包含表情的 2,000 字追问可发送");
            CheckConversation(popup, scroll);
            Click(popup, "展开原文");
            Click(popup, "置顶卡片");
            popup.DismissIfUnpinned();
            Require(popup.IsVisible && popup.IsPinned, "置顶时点击外部仍保留卡片");
            Click(popup, "关闭卡片");
            Require(!popup.IsVisible && !popup.IsPinned, "直接关闭置顶卡片");
            Require(original.Text.Length == 0, "关闭卡片清除原文");
            var next = new SelectionSnapshot { Release = point, Start = point, Text = new string('文', 8000), Anchor = selection.Anchor, Gesture = 2 };
            popup.ShowSelection(next);
            popup.Render(answer);
            Layout();
            Require(popup.IsVisible && !original.IsVisible, "同一帧内快速重开不被上次失焦事件关闭");
            Click(popup, "展开原文");
            var originalScroll = Find<ScrollViewer>(popup, "查看原文");
            Require(original.Text == next.Text && originalScroll.ScrollableHeight > 0 && originalScroll.ActualHeight <= 88,
                "长原文使用独立的限高滚动区");
            Require(question.Text == "" && !question.CanUndo, "重新划词不保留上一条追问草稿");
            Click(popup, "置顶卡片");
            popup.Close();
            Require(!popup.IsPinned, "系统关闭窗口时清除置顶状态");
        }

        private static void CheckReadingMenu(PopupWindow popup, TextBox text, ScrollViewer scroll)
        {
            double progress = scroll.VerticalOffset / scroll.ScrollableHeight;
            var menu = text.ContextMenu;
            menu.Opacity = 0;
            menu.PlacementTarget = text;
            menu.IsOpen = true;
            Layout();
            MenuItem Item(string label)
            {
                return menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, label));
            }
            Require(Item("复制所选文字").IsEnabled && !Item("恢复默认字号").IsEnabled, "菜单识别选区和默认字号");
            Item("放大字号").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            Layout();
            Require(text.FontSize == 15 && text.SelectionLength == 10 && text.SelectionStart == 4, "字号改变时保留文字选区");
            popup.SetReadingSize(25);
            Layout();
            Require(text.FontSize == 24 && Math.Abs(scroll.VerticalOffset / scroll.ScrollableHeight - progress) < 0.02,
                "放大到上限后保留阅读进度");
            text.Select(0, 0);
            menu.IsOpen = true;
            Layout();
            Require(!Item("放大字号").IsEnabled && !Item("复制所选文字").IsEnabled && Item("复制全部").IsEnabled,
                "最大字号下禁用放大，未选中时仍可复制全部");
            Item("恢复默认字号").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            Layout();
            Require(text.FontSize == 14, "菜单恢复默认字号");
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
        }

        private static void CheckReadingPlacement()
        {
            var work = new Rect(-1920, -120, 1920, 1080);
            foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.0 })
            {
                var sample = new SelectionSnapshot { Anchor = new Rect(-820, work.Bottom - 230 * scale, 120, 22 * scale) };
                bool above;
                double height = Placement.HeightBudget(sample, work, scale, 192, out above);
                Require(above && height >= 192, "靠近任务栏时加载卡和长文都优先放在上方");
                sample.Anchor = new Rect(-880, work.Bottom - 280 * scale, 120, 22 * scale);
                height = Placement.HeightBudget(sample, work, scale, 192, out above);
                var initial = Placement.Calculate(sample.Anchor, sample.Release, work, new Size(320, 176), scale, sample.Anchor, above);
                var expanded = Placement.Calculate(sample.Anchor, sample.Release, work, new Size(320, height), scale, sample.Anchor, above);
                Require(!above && height >= 232 && expanded.Bottom <= work.Bottom && initial.Top == expanded.Top,
                    "长文输出时在下方保持顶部位置");
            }
        }

        private static void CheckReadingPreferences()
        {
            string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                var storage = new XmlConfigurationFile(file);
                var store = new ConnectionStore(storage, new MemoryStore());
                store.Save(Example(), "test");
                Require(storage.Load().ReadingSize == 14, "未保存字号的旧配置使用默认值");
                store.SaveReadingSize(18);
                store.SaveThemePreference(ThemePreference.Dark);
                var saved = storage.Load();
                Require(saved.ReadingSize == 18 && saved.Active.Name == "测试" && saved.ThemePreference == ThemePreference.Dark,
                    "字号与主题和模型设置同时保留");
                store.SaveReadingSize(-1);
                Require(storage.Load().ReadingSize == 12, "字号下限保护");
            }
            finally { if (File.Exists(file)) File.Delete(file); }
        }

        private static void CheckConversation(PopupWindow popup, ScrollViewer scroll)
        {
            var turns = new List<ExplanationTurn> { new ExplanationTurn { Text = "解释", Status = AnswerStatus.Complete } };
            for (int i = 1; i <= 4; i++) turns.Add(new ExplanationTurn { Question = "追问 " + i,
                Text = "例子 " + i + new string('文', 70), Status = AnswerStatus.Complete });
            var chat = new Answer { Action = TextAction.Explain, Status = AnswerStatus.Complete, Explanation = turns };
            popup.Render(chat);
            Layout();
            Require(Find<TextBox>(popup, "第 1 次追问").IsReadOnly, "历史提问支持选中且只读");
            scroll.ScrollToTop();
            Layout();
            Click(popup, "重新生成第 1 条回答");
            Require(Controls<TextBlock>(popup).Any(t => t.Text.Contains("后续 4 轮")), "重新生成前告知将清除的轮数");
            Escape(popup);
            Require(popup.IsVisible && !Controls<Button>(popup).Any(b => AutomationProperties.GetName(b) == "取消重新生成"),
                "Esc 先取消重新生成确认");
            Click(popup, "回到最新回答");
            Require(scroll.ScrollableHeight - scroll.VerticalOffset < 1, "从对话中间跳到最后一条回答");
            turns[4] = new ExplanationTurn { Question = "替换后的问题", Text = "新回答", Status = AnswerStatus.Complete };
            popup.Render(chat);
            Layout();
            Require(Find<TextBox>(popup, "第 4 次追问").Text == "替换后的问题" && Find<TextBox>(popup, "第 5 条回答").Text == "新回答",
                "相同轮数时同步替换问题和回答");
        }
    }
}
