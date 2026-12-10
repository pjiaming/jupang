using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Jupang
{
    internal sealed class SettingsWindow : Window
    {
        private sealed class ProviderItem
        {
            public Provider Provider;
            public string Label;
            public override string ToString() { return Label; }
        }
        private sealed class FormDraft
        {
            public string Name;
            public Provider Provider;
            public Dictionary<Provider, Connection> Connections;
            public Dictionary<Provider, string> Keys;
        }
        private readonly ConnectionStore store;
        private readonly ComboBox provider = new ComboBox();
        private readonly TextBox name = new TextBox(), address = new TextBox(), model = new TextBox();
        private readonly PasswordBox password = new PasswordBox();
        private readonly TextBlock host = Ui.Text("", 14, "Muted"), keyHint = Ui.Text("", 14, "Muted"), error = Ui.Text("", 14, "Error");
        private readonly StackPanel customField;
        private readonly StackPanel form = new StackPanel(), management = new StackPanel(), modelList = new StackPanel();
        private readonly TextBlock managementError = Ui.Text("", 14, "Error");
        private readonly Button[] pages = new Button[2];
        private readonly Button save;
        private string editingId;
        private readonly Dictionary<Provider, Connection> drafts = new Dictionary<Provider, Connection>();
        private readonly Dictionary<Provider, string> keys = new Dictionary<Provider, string>();
        private readonly Dictionary<string, FormDraft> formDrafts = new Dictionary<string, FormDraft>();
        private Provider current;
        private bool loading, initialFocus = true;
        public event Action<bool> ConnectionChanged;
        internal event Action Presented;

        internal SettingsWindow(ConnectionStore store, bool manage = false)
        {
            this.store = store;
            Title = "句旁 · 模型连接";
            Ui.PrepareWindow(this, true, false);
            Width = Math.Min(440, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MaxHeight = SystemParameters.WorkArea.Height;
            var frame = new Border { Padding = new Thickness(29) };
            frame.SetResourceReference(Border.BackgroundProperty, "Surface");
            var content = new StackPanel();
            var body = form;
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
            scroll.SetResourceReference(StyleProperty, "ReadingScroll");
            frame.Child = scroll;
            Content = frame;
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 26) };
            var close = Ui.CloseButton("关闭设置", (s, e) => Close());
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            var title = Ui.Text("模型连接", 24);
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(title);
            header.MouseLeftButtonDown += (s, e) => { if (!close.IsMouseOver && e.LeftButton == MouseButtonState.Pressed) DragMove(); };
            content.Children.Add(header);
            var navigation = new Grid();
            navigation.ColumnDefinitions.Add(new ColumnDefinition());
            navigation.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < pages.Length; i++)
            {
                bool managementPage = i == 1;
                var page = Ui.Button(i == 0 ? "连接设置" : "模型管理", (s, e) => ShowPage(managementPage));
                page.Height = 36;
                pages[i] = page;
                Grid.SetColumn(page, i);
                navigation.Children.Add(page);
            }
            var navigationFrame = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 22), Child = navigation };
            navigationFrame.SetResourceReference(Border.BackgroundProperty, "SegmentTrack");
            content.Children.Add(navigationFrame);
            content.Children.Add(form);
            content.Children.Add(management);
            management.Children.Add(modelList);
            managementError.Margin = new Thickness(0, 10, 0, 0);
            managementError.Visibility = Visibility.Collapsed;
            management.Children.Add(managementError);
            name.MaxLength = 80;
            AutomationProperties.SetHelpText(name, "自己起一个便于区分的名称，例如「日常翻译」。");
            var nameField = Field("名称", name);
            nameField.Margin = new Thickness(0, 0, 0, 22);
            body.Children.Add(nameField);
            provider.ItemsSource = new[] {
                new ProviderItem { Provider = Provider.DeepSeek, Label = "DeepSeek" },
                new ProviderItem { Provider = Provider.OpenAI, Label = "OpenAI" },
                new ProviderItem { Provider = Provider.Anthropic, Label = "Anthropic（Claude）" },
                new ProviderItem { Provider = Provider.Gemini, Label = "Google Gemini" },
                new ProviderItem { Provider = Provider.Custom, Label = "自定义（OpenAI 兼容）" }
            };
            body.Children.Add(Field("服务商", provider));
            host.Margin = new Thickness(1, 8, 0, 0);
            body.Children.Add(host);
            customField = Field("API 地址", address);
            customField.Margin = new Thickness(0, 22, 0, 0);
            body.Children.Add(customField);
            password.MaxLength = 2048;
            var keyField = Field("API Key", password);
            keyField.Margin = new Thickness(0, 22, 0, 0);
            body.Children.Add(keyField);
            keyHint.Margin = new Thickness(1, 8, 0, 0);
            body.Children.Add(keyHint);
            model.MaxLength = 256;
            AutomationProperties.SetHelpText(model, "填写服务商控制台标注的 API 模型名称或版本标识。");
            var modelField = Field("模型 ID", model);
            modelField.Margin = new Thickness(0, 22, 0, 0);
            body.Children.Add(modelField);
            error.Margin = new Thickness(0, 14, 0, 0);
            error.Visibility = Visibility.Collapsed;
            body.Children.Add(error);
            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 28, 0, 0) };
            var cancel = Ui.Button("取消", (s, e) => Close());
            cancel.Padding = new Thickness(20, 7, 20, 7);
            cancel.MinWidth = 80;
            cancel.MinHeight = 38;
            cancel.SetResourceReference(BackgroundProperty, "Secondary");
            cancel.SetResourceReference(BorderBrushProperty, "Line");
            save = Ui.Button("保存", OnSave);
            save.SetResourceReference(StyleProperty, "PrimaryButton");
            save.Padding = new Thickness(20, 7, 20, 7);
            save.MinWidth = 80;
            save.MinHeight = 38;
            save.Margin = new Thickness(10, 0, 0, 0);
            save.IsDefault = true;
            foot.Children.Add(cancel);
            foot.Children.Add(save);
            body.Children.Add(foot);
            provider.SelectionChanged += (s, e) =>
            {
                if (loading) return;
                drafts[current].BaseAddress = address.Text;
                drafts[current].Model = model.Text;
                keys[current] = password.Password;
                current = ((ProviderItem)provider.SelectedItem).Provider;
                LoadProvider();
            };
            address.TextChanged += (s, e) =>
            {
                if (loading || current != Provider.Custom) return;
                // Changing even an unsaved custom address never carries its old secret forward.
                password.Clear();
                keys[current] = "";
                UpdateKeyHint();
            };
            LoadConnection(null);
            ShowPage(manage);
            SourceInitialized += (s, e) => NativeMethods.StyleWindow(this, false);
            Loaded += (s, e) => { if (IsActive) FocusInitialField(); };
            Activated += (s, e) => { if (IsLoaded) FocusInitialField(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
            Closed += (s, e) => { CompositionTarget.Rendering -= NotifyPresentation; password.Clear(); keys.Clear(); drafts.Clear(); formDrafts.Clear(); };
        }

        private void FocusInitialField()
        {
            if (!initialFocus) return;
            initialFocus = false;
            if (IsManagementVisible) pages[1].Focus(); else name.Focus();
        }

        internal void PreparePresentation()
        {
            CompositionTarget.Rendering -= NotifyPresentation;
            CompositionTarget.Rendering += NotifyPresentation;
        }
        private void NotifyPresentation(object sender, EventArgs args)
        {
            CompositionTarget.Rendering -= NotifyPresentation;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
            {
                if (IsVisible && Presented != null) Presented();
            }));
        }

        internal bool IsManagementVisible { get { return management.Visibility == Visibility.Visible; } }
        internal void ShowPage(bool manage)
        {
            if (!manage && editingId != null)
            {
                RememberForm();
                RestoreForm(null);
            }
            DisplayPage(manage);
        }
        private void DisplayPage(bool manage)
        {
            form.Visibility = manage ? Visibility.Collapsed : Visibility.Visible;
            management.Visibility = manage ? Visibility.Visible : Visibility.Collapsed;
            save.IsDefault = !manage;
            for (int i = 0; i < pages.Length; i++)
            {
                bool selected = manage == (i == 1);
                pages[i].SetResourceReference(BackgroundProperty, selected ? "Selection" : "TransparentBrush");
                pages[i].SetResourceReference(ForegroundProperty, selected ? "SelectionInk" : "Muted");
                pages[i].FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                AutomationProperties.SetItemStatus(pages[i], selected ? "当前页面" : "");
            }
            if (manage) RefreshManagement();
        }
        internal void EditConnection(string id)
        {
            RememberForm();
            RestoreForm(id);
            DisplayPage(false);
            name.Focus();
        }
        private void RememberForm()
        {
            drafts[current].BaseAddress = address.Text;
            drafts[current].Model = model.Text;
            keys[current] = password.Password;
            formDrafts[editingId ?? ""] = new FormDraft { Name = name.Text, Provider = current,
                Connections = drafts.ToDictionary(pair => pair.Key, pair => pair.Value.Clone()),
                Keys = new Dictionary<Provider, string>(keys) };
        }
        private void RestoreForm(string id)
        {
            FormDraft draft;
            if (!formDrafts.TryGetValue(id ?? "", out draft))
            {
                LoadConnection(id == null ? null : store.Configuration.Connections.First(c => c.Id == id));
                return;
            }
            loading = true;
            editingId = id;
            current = draft.Provider;
            drafts.Clear();
            foreach (var pair in draft.Connections) drafts.Add(pair.Key, pair.Value.Clone());
            keys.Clear();
            foreach (var pair in draft.Keys) keys.Add(pair.Key, pair.Value);
            name.Text = draft.Name;
            provider.SelectedItem = ((IEnumerable<ProviderItem>)provider.ItemsSource).First(i => i.Provider == current);
            LoadProvider();
        }
        private void LoadConnection(Connection connection)
        {
            loading = true;
            editingId = connection == null ? null : connection.Id;
            password.Clear();
            foreach (Provider id in Enum.GetValues(typeof(Provider)))
            {
                drafts[id] = new Connection { Provider = id, BaseAddress = Connection.DefaultAddress(id), Name = "", Model = "" };
                keys[id] = "";
            }
            current = connection == null ? Provider.DeepSeek : connection.Provider;
            if (connection != null) drafts[current] = connection.Clone();
            name.Text = connection == null ? "" : connection.Name;
            provider.SelectedItem = ((IEnumerable<ProviderItem>)provider.ItemsSource).First(i => i.Provider == current);
            LoadProvider();
        }
        private void RefreshManagement()
        {
            modelList.Children.Clear();
            managementError.Visibility = Visibility.Collapsed;
            if (store.Configuration.Connections.Count == 0)
            {
                var empty = Ui.Text("还没有保存的模型连接", 16);
                empty.Margin = new Thickness(0, 10, 0, 18);
                modelList.Children.Add(empty);
                modelList.Children.Add(Ui.Text("切到「连接设置」添加。", 14, "Muted"));
                return;
            }
            if (store.Configuration.Active == null)
            {
                var note = Ui.Text("尚未选择当前模型，请点「使用」。", 14, "Muted");
                note.Margin = new Thickness(0, 0, 0, 18);
                modelList.Children.Add(note);
            }
            var connections = store.Configuration.Connections.OrderByDescending(c => c.Id == store.Configuration.CurrentConnectionId).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var connection in connections)
            {
                string id = connection.Id;
                string label = connection.Name;
                bool active = store.Configuration.CurrentConnectionId == id;
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
                var connectionName = Ui.Text(label, 16);
                connectionName.FontWeight = FontWeights.SemiBold;
                row.Children.Add(connectionName);
                var modelName = Ui.Text(Connection.ProviderLabel(connection.Provider) + " · " + connection.Model, 15);
                modelName.Margin = new Thickness(0, 5, 0, 3);
                row.Children.Add(modelName);
                row.Children.Add(Ui.Text(new Uri(connection.BaseAddress).Host, 14, "Muted"));
                var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
                var use = Ui.Button(active ? "当前使用" : "使用", (s, e) => ChangeConnection(() => store.SelectConnection(id)));
                use.IsEnabled = !active;
                if (active) use.Opacity = 1;
                use.SetResourceReference(ForegroundProperty, active ? "Muted" : "AccentInk");
                AutomationProperties.SetName(use, (active ? "当前使用 " : "使用 ") + label);
                var edit = Ui.Button("编辑", (s, e) =>
                {
                    EditConnection(id);
                });
                AutomationProperties.SetName(edit, "编辑 " + label);
                var confirmation = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
                var remove = Ui.Button("删除", (s, e) =>
                {
                    confirmation.Visibility = Visibility.Visible;
                    use.IsEnabled = edit.IsEnabled = false;
                    ((Button)s).Visibility = Visibility.Collapsed;
                });
                AutomationProperties.SetName(remove, "删除 " + label);
                actions.Children.Add(use);
                actions.Children.Add(edit);
                actions.Children.Add(remove);
                row.Children.Add(actions);
                confirmation.Children.Add(Ui.Text("同时删除此连接与本机 API Key？", 14));
                var confirmActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
                var cancel = Ui.Button("取消", (s, e) =>
                {
                    confirmation.Visibility = Visibility.Collapsed;
                    use.IsEnabled = !active;
                    edit.IsEnabled = true;
                    remove.Visibility = Visibility.Visible;
                });
                AutomationProperties.SetName(cancel, "取消删除 " + label);
                var confirm = Ui.Button("确认删除", (s, e) =>
                {
                    if (!ChangeConnection(() => store.Remove(id), active)) return;
                    formDrafts.Remove(id);
                    if (editingId == id) RestoreForm(null);
                });
                confirm.SetResourceReference(ForegroundProperty, "Error");
                AutomationProperties.SetName(confirm, "确认删除 " + label);
                confirmActions.Children.Add(cancel);
                confirmActions.Children.Add(confirm);
                confirmation.Children.Add(confirmActions);
                row.Children.Add(confirmation);
                var separator = Ui.Line();
                separator.Margin = new Thickness(0, 16, 0, 0);
                row.Children.Add(separator);
                modelList.Children.Add(row);
            }
        }
        private bool ChangeConnection(Action change, bool affectsActiveConnection = true)
        {
            try
            {
                change();
                var handler = ConnectionChanged;
                if (handler != null) handler(affectsActiveConnection);
                RefreshManagement();
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is Win32Exception || exception is ArgumentException)
            {
                managementError.Text = "操作未完成，请检查本机配置及 Windows 凭据管理器后重试。";
                managementError.Visibility = Visibility.Visible;
                return false;
            }
        }

        private static StackPanel Field(string label, Control control)
        {
            AutomationProperties.SetName(control, label);
            var panel = new StackPanel();
            var caption = new Label { Content = label, Target = control, Padding = new Thickness(1, 0, 0, 8), FontSize = 14 };
            caption.SetResourceReference(ForegroundProperty, "Ink");
            panel.Children.Add(caption);
            panel.Children.Add(control);
            return panel;
        }
        private void LoadProvider()
        {
            loading = true;
            var connection = drafts[current];
            address.Text = connection.BaseAddress;
            model.Text = connection.Model;
            password.Password = keys[current];
            customField.Visibility = current == Provider.Custom ? Visibility.Visible : Visibility.Collapsed;
            host.Visibility = current == Provider.Custom ? Visibility.Collapsed : Visibility.Visible;
            host.Text = current == Provider.Custom ? "" : "发送至 " + new Uri(Connection.DefaultAddress(current)).Host;
            string label = editingId == null ? "保存" : "保存修改";
            save.Content = label;
            AutomationProperties.SetName(save, label);
            error.Visibility = Visibility.Collapsed;
            loading = false;
            UpdateKeyHint();
        }
        private void UpdateKeyHint()
        {
            try
            {
                var connection = new Connection { Id = editingId, Provider = current, BaseAddress = address.Text };
                bool saved = store.HasKey(connection);
                keyHint.Text = saved ? "此连接已保存 Key；留空可继续使用。" : "请为此连接填写 Key，仅保存在 Windows 凭据管理器。";
            }
            catch (ArgumentException) { keyHint.Text = "新地址需要单独填写 Key。"; }
            catch (Win32Exception) { keyHint.Text = "Windows 凭据暂时不可读，请重新填写 Key。"; }
        }
        private void OnSave(object sender, RoutedEventArgs args)
        {
            try
            {
                string warning = store.Save(new Connection { Id = editingId, Name = name.Text, Provider = current, BaseAddress = address.Text, Model = model.Text }, password.Password);
                var handler = ConnectionChanged;
                if (handler != null) handler(true);
                if (warning != null) MessageBox.Show(this, warning, "句旁", MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
            }
            catch (ArgumentException exception) { ShowError(exception.Message); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is Win32Exception)
            { ShowError("保存失败，原连接未更改。请检查本机配置目录及 Windows 凭据管理器后重试。"); }
        }
        internal void ShowError(string text) { error.Text = text; error.Visibility = Visibility.Visible; }
    }
}
