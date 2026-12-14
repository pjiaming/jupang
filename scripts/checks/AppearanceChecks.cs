using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Jupang
{
    internal static partial class Checks
    {
        private static void CheckAppearance()
        {
            using (var palette = new Theme(new ResourceDictionary(), Application.Current.Dispatcher))
            {
                foreach (bool dark in new[] { false, true })
                foreach (bool highContrast in new[] { false, true })
                {
                    palette.Apply(dark ? Colors.Black : Colors.White, dark ? Colors.White : Colors.Black,
                        dark ? Colors.Yellow : Colors.DarkBlue, highContrast, false);
                    void Readable(string ink, string paper)
                    {
                        Require(Theme.Contrast(palette.ColorValue(ink), palette.ColorValue(paper)) >= 4.5,
                            "文字可读性 " + ink + " / " + paper);
                    }
                    Readable("Ink", "Surface");
                    Readable("Ink", "Bubble");
                    Readable("Hint", "Surface");
                    Readable("Muted", "ModelSurface");
                    Readable("Error", "Surface");
                    Readable("Success", "CurrentModelSurface");
                    Readable("SelectionInk", "Selection");
                    Readable("HoverInk", "Hover");
                    Readable("OnAccent", "AccentFill");
                    Readable("OnAccent", "AccentPressed");
                }
            }
        }

        private static void CheckSetup()
        {
            var memory = new MemoryStore();
            var store = new ConnectionStore(memory, memory);
            var response = new Response { Type = "application/json", Data = "{\"choices\":[{\"message\":{\"content\":\"你好\"}}]}" };
            var window = new SettingsWindow(store, true, new ModelClient(response))
                { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            window.Show();
            Layout();
            window.MaxWidth = window.Width = 320;
            window.MaxHeight = 465;
            Layout();
            Click(window, "添加第一个模型");
            var name = Find<TextBox>(window, "名称");
            var provider = Find<ComboBox>(window, "服务商");
            var password = Find<PasswordBox>(window, "API Key");
            Find<ComboBox>(window, "服务商").SelectedIndex = (int)Provider.Custom;
            Layout();
            var endpoint = Find<TextBox>(window, "API 地址");
            var model = Find<TextBox>(window, "模型 ID");
            void CheckError(Control field, string action)
            {
                Click(window, action);
                var message = AutomationProperties.GetItemStatus(field);
                Require(!string.IsNullOrEmpty(message), "错误标记在相应输入框");
                var notice = Controls<TextBlock>(window).Single(t => t.Text == message);
                var form = Controls<ScrollViewer>(window).First(s => s.Content is StackPanel);
                var top = field.TranslatePoint(new Point(), form).Y;
                var bottom = notice.TranslatePoint(new Point(0, notice.ActualHeight), form).Y;
                Require(top >= -1 && bottom <= form.ActualHeight + 1 && bottom > top + field.ActualHeight,
                    "小窗口中校验提示与输入框同时可见");
            }
            CheckError(name, "保存并使用");
            endpoint.Text = "http://example.invalid";
            CheckError(endpoint, "测试连接");
            endpoint.Text = "https://example.invalid/v1";
            CheckError(model, "测试连接");
            model.Text = "example";
            CheckError(password, "测试连接");
            Require(response.Sent == 0, "表单未填完不发送测试请求");
            password.Password = "example";
            Click(window, "测试连接");
            Require(response.Sent == 1 && store.Configuration.Connections.Count == 0, "测试连接无需先填名称或保存");
            endpoint.Text = "https://other.invalid/v1";
            Require(password.Password.Length == 0 && provider.SelectedIndex == (int)Provider.Custom, "修改地址时清空上个地址的输入");
            var save = Find<Button>(window, "保存并使用");
            Require(save.TranslatePoint(new Point(save.ActualWidth, 0), window).X <= window.ActualWidth, "窄窗显示完整保存按钮");
            window.Close();
        }
    }
}
