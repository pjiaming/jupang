using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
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
        private sealed class ConnectionTestView
        {
            internal readonly Button Button;
            internal readonly TextBlock Status = Ui.Text("", 13, "Muted");
            internal readonly DockPanel Feedback = new DockPanel { Margin = new Thickness(0, 9, 0, 0), Visibility = Visibility.Collapsed };
            private readonly FrameworkElement success = Ui.Icon("check", 16), failure = Ui.Icon("warning", 16);
            private readonly StackPanel idle, testing;
            private readonly string accessibleName;

            internal ConnectionTestView(string label, string accessibleName = null)
            {
                this.accessibleName = accessibleName ?? label;
                Button = new Button();
                AutomationProperties.SetName(Button, this.accessibleName);
                idle = Ui.IconLabel("test", label);
                testing = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                testing.Children.Add(Ui.Loading("正在测试模型响应"));
                testing.Children.Add(new TextBlock { Text = "取消", Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                Button.Content = idle;
                success.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Success");
                failure.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Error");
                foreach (var glyph in new[] { success, failure })
                {
                    glyph.Visibility = Visibility.Collapsed;
                    glyph.Margin = new Thickness(0, 1, 6, 0);
                    glyph.VerticalAlignment = VerticalAlignment.Top;
                    DockPanel.SetDock(glyph, Dock.Left);
                    Feedback.Children.Add(glyph);
                }
                AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);
                Feedback.Children.Add(Status);
            }
            internal void Show(string message, bool busy = false, bool failed = false, bool succeeded = false)
            {
                Status.Text = message;
                Status.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Error" : succeeded ? "Success" : "Muted");
                failure.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
                success.Visibility = succeeded ? Visibility.Visible : Visibility.Collapsed;
                Feedback.Visibility = !busy && message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                Button.Content = busy ? testing : idle;
                Button.ToolTip = busy ? "取消测试" : null;
                AutomationProperties.SetName(Button, busy ? "取消" + accessibleName : accessibleName);
                AutomationProperties.SetItemStatus(Button, message);
                if (Feedback.Visibility == Visibility.Visible) Reveal(Feedback);
            }
            internal void Clear()
            {
                Show("");
            }
        }
        private readonly ConnectionStore store;
        private readonly ConnectionTestView formTest = new ConnectionTestView("测试连接");
        private ModelClient testClient;
        private CancellationTokenSource pendingTest;
        private ConnectionTestView activeTest;
        private readonly ComboBox provider = new ComboBox();
        private readonly TextBox name = new TextBox(), address = new TextBox(), model = new TextBox();
        private readonly PasswordBox password = new PasswordBox();
        private readonly TextBlock host = Ui.Text("", 12, "Muted"), keyHint = Ui.Text("", 12, "Muted"), error = Ui.Text("", 13, "Error");
        private readonly Dictionary<Control, StackPanel> fields = new Dictionary<Control, StackPanel>();
        private readonly TextBlock fieldError = Ui.Text("", 13, "Error");
        private Control invalidField;
        private readonly StackPanel customField;
        private readonly TextBlock title = Ui.Text("模型连接", 22);
        private readonly Button addConnection;
        private readonly StackPanel form = new StackPanel(), formFooter = new StackPanel(), modelList = new StackPanel();
        private readonly ScrollViewer formScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        private readonly Grid management = new Grid();
        private readonly Grid modelSearch = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        private readonly TextBox search = new TextBox { MinHeight = 38, FontSize = 13, Padding = new Thickness(32, 7, 32, 7) };
        private readonly TextBlock modelCount = Ui.Text("", 13, "Muted");
        private readonly StackPanel noMatches = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        private readonly Dictionary<Border, string> modelRows = new Dictionary<Border, string>();
        private ConnectionConfiguration listedConfiguration;
        private readonly ScrollViewer modelScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 8, 0) };
        private const string CostHint = "测试会发送一条短句，可能产生少量 API 费用。";
        private readonly TextBlock testHint = Ui.Text(CostHint, 12, "Muted");
        private readonly TextBlock managementMessage = Ui.Text("", 13, "Muted");
        private readonly Button[] pages = new Button[2];
        private readonly Button save;
        private string editingId;
        private Action cancelRemoval;
        private readonly Dictionary<Provider, Connection> drafts = new Dictionary<Provider, Connection>();
        private readonly Dictionary<Provider, string> keys = new Dictionary<Provider, string>();
        private readonly Dictionary<string, FormDraft> formDrafts = new Dictionary<string, FormDraft>();
        private Provider current;
        private bool loading, initialFocus = true;
        public event Action<bool> ConnectionChanged;
        internal event Action Presented;

        internal SettingsWindow(ConnectionStore store, bool manage = false, ModelClient testClient = null)
        {
            this.store = store;
            this.testClient = testClient;
            Title = "句旁 · 模型连接";
            Ui.PrepareWindow(this, true, false);
            Width = Math.Min(440, SystemParameters.WorkArea.Width);
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MaxHeight = SystemParameters.WorkArea.Height;
            var frame = new Border { Padding = new Thickness(24, 20, 24, 22) };
            frame.SetResourceReference(Border.BackgroundProperty, "Surface");
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition());
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var body = form;
            formScroll.SetResourceReference(StyleProperty, "ReadingScroll");
            formScroll.Content = form;
            frame.Child = content;
            Content = frame;
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18), Background = Brushes.Transparent };
            var close = Ui.CloseButton("关闭设置", (s, e) => Close());
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            addConnection = Ui.Button("新增连接", (s, e) => NewConnection(), "add");
            addConnection.Margin = new Thickness(0, 0, 8, 0);
            addConnection.FontSize = 13;
            addConnection.SetResourceReference(BackgroundProperty, "Secondary");
            DockPanel.SetDock(addConnection, Dock.Right);
            header.Children.Add(addConnection);
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(title);
            header.MouseLeftButtonDown += (s, e) =>
            {
                if (close.IsMouseOver || addConnection.IsMouseOver || e.LeftButton != MouseButtonState.Pressed) return;
                DragMove();
                FitToMonitor();
            };
            content.Children.Add(header);
            var navigation = new Grid();
            navigation.ColumnDefinitions.Add(new ColumnDefinition());
            navigation.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < pages.Length; i++)
            {
                bool managementPage = i == 1;
                var page = Ui.Button(i == 0 ? "连接设置" : "模型管理", (s, e) => ShowPage(managementPage));
                page.Height = 34;
                page.FontSize = 14;
                page.Padding = new Thickness(6, 3, 6, 3);
                pages[i] = page;
                Grid.SetColumn(page, i);
                navigation.Children.Add(page);
            }
            var navigationFrame = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 18), Child = navigation };
            navigationFrame.SetResourceReference(Border.BackgroundProperty, "SegmentTrack");
            Grid.SetRow(navigationFrame, 1);
            content.Children.Add(navigationFrame);
            Grid.SetRow(formScroll, 2);
            content.Children.Add(formScroll);
            Grid.SetRow(formFooter, 3);
            content.Children.Add(formFooter);
            Grid.SetRow(management, 2);
            content.Children.Add(management);
            management.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            management.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            management.RowDefinitions.Add(new RowDefinition());
            management.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            managementMessage.Margin = new Thickness(0, 0, 0, 16);
            AutomationProperties.SetLiveSetting(managementMessage, AutomationLiveSetting.Polite);
            managementMessage.Visibility = Visibility.Collapsed;
            management.Children.Add(managementMessage);
            modelSearch.ColumnDefinitions.Add(new ColumnDefinition());
            modelSearch.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var searchField = new Grid();
            searchField.Children.Add(search);
            AutomationProperties.SetName(search, "搜索模型");
            AutomationProperties.SetAcceleratorKey(search, "Ctrl+F");
            var magnifier = Ui.Icon("search", 17);
            magnifier.HorizontalAlignment = HorizontalAlignment.Left;
            magnifier.Margin = new Thickness(11, 0, 0, 0);
            magnifier.IsHitTestVisible = false;
            searchField.Children.Add(magnifier);
            var searchHint = Ui.Text("搜索名称、模型、服务商或地址", 13, "Hint");
            searchHint.Margin = new Thickness(36, 0, 32, 0);
            searchHint.TextWrapping = TextWrapping.NoWrap;
            searchHint.TextTrimming = TextTrimming.CharacterEllipsis;
            searchHint.VerticalAlignment = VerticalAlignment.Center;
            searchHint.IsHitTestVisible = false;
            searchField.Children.Add(searchHint);
            var clearSearch = Ui.CloseButton("清空模型搜索", (s, e) => { search.Clear(); search.Focus(); });
            clearSearch.Width = clearSearch.Height = clearSearch.MinHeight = 24;
            clearSearch.HorizontalAlignment = HorizontalAlignment.Right;
            clearSearch.Margin = new Thickness(0, 0, 7, 0);
            clearSearch.SetResourceReference(BackgroundProperty, "TransparentBrush");
            clearSearch.Visibility = Visibility.Collapsed;
            searchField.Children.Add(clearSearch);
            modelSearch.Children.Add(searchField);
            modelCount.Margin = new Thickness(12, 0, 0, 0);
            modelCount.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(modelCount, 1);
            modelSearch.Children.Add(modelCount);
            Grid.SetRow(modelSearch, 1);
            management.Children.Add(modelSearch);
            modelScroll.SetResourceReference(StyleProperty, "ReadingScroll");
            modelScroll.MaxHeight = 400;
            modelScroll.Content = modelList;
            AutomationProperties.SetName(modelScroll, "已保存的模型");
            Grid.SetRow(modelScroll, 2);
            management.Children.Add(modelScroll);
            testHint.Margin = new Thickness(0, 12, 0, 0);
            testHint.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(testHint, 3);
            management.Children.Add(testHint);
            var noResults = Ui.Text("没有匹配的模型", 15);
            noResults.HorizontalAlignment = HorizontalAlignment.Center;
            noResults.FontWeight = FontWeights.SemiBold;
            noMatches.Children.Add(noResults);
            var resetSearch = Ui.Button("查看全部模型", (s, e) => { search.Clear(); search.Focus(); });
            resetSearch.SetResourceReference(StyleProperty, "MessageAction");
            resetSearch.Margin = new Thickness(0, 12, 0, 0);
            resetSearch.HorizontalAlignment = HorizontalAlignment.Center;
            noMatches.Children.Add(resetSearch);
            search.TextChanged += (s, e) =>
            {
                searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                clearSearch.Visibility = search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                FilterManagement();
                modelScroll.ScrollToTop();
            };
            modelScroll.SizeChanged += (s, e) =>
            {
                if (search.Text.Length > 0) modelList.MinHeight = e.NewSize.Height;
                CenterNoMatches();
            };
            formScroll.ScrollChanged += (s, e) =>
            {
                if (e.OriginalSource == formScroll)
                    form.Margin = new Thickness(0, 0, formScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 8 : 0, 0);
            };
            name.MaxLength = 80;
            AutomationProperties.SetHelpText(name, "自己起一个便于区分的名称，例如「日常翻译」。");
            var nameField = Field("名称", name, "例如「日常翻译」");
            nameField.Margin = new Thickness(0);
            body.Children.Add(nameField);
            provider.ItemsSource = new[] {
                new ProviderItem { Provider = Provider.DeepSeek, Label = "DeepSeek" },
                new ProviderItem { Provider = Provider.OpenAI, Label = "OpenAI" },
                new ProviderItem { Provider = Provider.Anthropic, Label = "Anthropic（Claude）" },
                new ProviderItem { Provider = Provider.Gemini, Label = "Google Gemini" },
                new ProviderItem { Provider = Provider.Custom, Label = "自定义（OpenAI 兼容）" }
            };
            Ui.ScrollPastComboBox(provider, formScroll);
            body.Children.Add(Field("服务商", provider, note: host));
            customField = Field("API 地址", address, "https://example.com/v1");
            body.Children.Add(customField);
            model.MaxLength = 256;
            AutomationProperties.SetHelpText(model, "填写服务商控制台标注的 API 模型名称或版本标识。");
            body.Children.Add(Field("模型 ID", model, "填写服务商提供的 API 模型名称"));
            password.MaxLength = 2048;
            var keyField = Field("API Key", password);
            body.Children.Add(keyField);
            keyHint.Margin = new Thickness(1, 6, 0, 0);
            body.Children.Add(keyHint);
            fieldError.Margin = new Thickness(1, 5, 0, 0);
            AutomationProperties.SetLiveSetting(fieldError, AutomationLiveSetting.Assertive);
            var rule = Ui.Line();
            rule.Margin = new Thickness(0, 16, 0, 0);
            formFooter.Children.Add(rule);
            var formTestHint = Ui.Text(CostHint, 12, "Muted");
            formTestHint.Margin = new Thickness(1, 12, 0, 0);
            formFooter.Children.Add(formTestHint);
            formFooter.Children.Add(formTest.Feedback);
            error.Margin = new Thickness(0, 14, 0, 0);
            error.Visibility = Visibility.Collapsed;
            formFooter.Children.Add(error);
            var foot = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            formTest.Button.MinHeight = 38;
            formTest.Button.MinWidth = 96;
            formTest.Button.FontSize = 13;
            formTest.Button.Padding = new Thickness(6, 4, 6, 4);
            formTest.Button.SetResourceReference(BackgroundProperty, "Secondary");
            formTest.Button.Click += (s, e) => TestConnection(formTest, new Connection { Id = editingId, Provider = current, BaseAddress = address.Text, Model = model.Text }, password.Password);
            var cancel = Ui.Button("取消", (s, e) => Close());
            cancel.FontSize = 14;
            cancel.Padding = new Thickness(10, 5, 10, 5);
            cancel.MinWidth = 64;
            cancel.MinHeight = 38;
            save = Ui.Button("保存", OnSave);
            save.SetResourceReference(StyleProperty, "PrimaryButton");
            save.FontSize = 14;
            save.Padding = new Thickness(14, 5, 14, 5);
            save.MinWidth = 96;
            save.MinHeight = 38;
            save.Margin = new Thickness(6, 0, 0, 0);
            save.IsDefault = true;
            Grid.SetColumn(cancel, 2);
            Grid.SetColumn(save, 3);
            foot.Children.Add(formTest.Button);
            foot.Children.Add(cancel);
            foot.Children.Add(save);
            formFooter.Children.Add(foot);
            provider.SelectionChanged += (s, e) =>
            {
                if (loading) return;
                ClearConnectionTest();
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
            name.TextChanged += (s, e) => ClearFormFeedback(name);
            address.TextChanged += (s, e) => ClearFormFeedback(address);
            model.TextChanged += (s, e) => ClearFormFeedback(model);
            password.PasswordChanged += (s, e) => ClearFormFeedback(password);
            LoadConnection(null);
            DisplayPage(manage);
            SourceInitialized += (s, e) => NativeMethods.StyleWindow(this, false);
            Loaded += (s, e) => { FitToMonitor(); if (IsActive) FocusInitialField(); };
            SizeChanged += (s, e) => KeepOnScreen();
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(FitToMonitor));
            Activated += (s, e) => { if (IsLoaded) FocusInitialField(); };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && modelSearch.IsVisible)
                {
                    search.Focus();
                    search.SelectAll();
                    e.Handled = true;
                    return;
                }
                if (e.Key != Key.Escape) return;
                if (provider.IsDropDownOpen) provider.IsDropDownOpen = false;
                else if (cancelRemoval != null) cancelRemoval();
                else if (pendingTest != null) CancelConnectionTest();
                else if (IsManagementVisible && search.Text.Length > 0) { search.Clear(); search.Focus(); }
                else Close();
                e.Handled = true;
            };
            Closed += (s, e) =>
            {
                CompositionTarget.Rendering -= NotifyPresentation;
                ClearConnectionTest();
                if (this.testClient != null) this.testClient.Dispose();
                password.Clear(); keys.Clear(); drafts.Clear(); formDrafts.Clear();
            };
        }

        private void FitToMonitor()
        {
            if (!IsVisible) return;
            NativeMethods.Rect bounds;
            if (!NativeMethods.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(this).Handle, out bounds)) return;
            var work = NativeMethods.WorkArea(bounds.Center);
            double scale = NativeMethods.MonitorScale(bounds.Center);
            Width = Math.Min(440, work.Width / scale);
            MaxHeight = work.Height / scale;
            KeepOnScreen();
        }
        private void KeepOnScreen()
        {
            if (!IsLoaded || !IsVisible || WindowState != WindowState.Normal) return;
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            NativeMethods.Rect bounds;
            if (!NativeMethods.GetWindowRect(handle, out bounds)) return;
            var rect = bounds.ToRect();
            var work = NativeMethods.WorkArea(bounds.Center);
            int x = (int)Math.Max(work.Left, Math.Min(rect.Left, work.Right - rect.Width));
            int y = (int)Math.Max(work.Top, Math.Min(rect.Top, work.Bottom - rect.Height));
            if (x != bounds.Left || y != bounds.Top) NativeMethods.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x15);
        }
        private static void Reveal(FrameworkElement element)
        {
            element.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                if (element.IsVisible) element.BringIntoView();
            }));
        }

        private void FocusInitialField()
        {
            if (!initialFocus) return;
            initialFocus = false;
            if (IsManagementVisible) { if (modelSearch.IsVisible) search.Focus(); else pages[1].Focus(); }
            else name.Focus();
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
            if (manage == IsManagementVisible) return;
            DisplayPage(manage);
        }
        private void DisplayPage(bool manage)
        {
            if (cancelRemoval != null) cancelRemoval();
            ClearConnectionTest();
            title.Text = !manage && editingId != null ? "编辑连接" : "模型连接";
            addConnection.Visibility = manage ? (store.Configuration.Connections.Count == 0 ? Visibility.Collapsed : Visibility.Visible)
                : editingId != null ? Visibility.Visible : Visibility.Collapsed;
            formScroll.Visibility = formFooter.Visibility = manage ? Visibility.Collapsed : Visibility.Visible;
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
            if (manage)
            {
                if (listedConfiguration != store.Configuration) RefreshManagement();
            }
            else
            {
                formScroll.ScrollToTop();
                UpdateSaveLabel();
            }
        }
        private void NewConnection()
        {
            if (editingId != null) { RememberForm(); RestoreForm(null); }
            DisplayPage(false);
            name.Focus();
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
        private void FilterManagement()
        {
            if (cancelRemoval != null) cancelRemoval();
            managementMessage.Visibility = Visibility.Collapsed;
            int total = modelRows.Count;
            if (total == 0) return;
            string query = search.Text.Trim();
            // Preserve the current viewport while filtering, without forcing the
            // scroll viewer to extend beyond a smaller monitor's work area.
            modelList.MinHeight = query.Length == 0 ? 0 : modelScroll.ActualHeight;
            int matches = 0;
            foreach (var row in modelRows)
            {
                bool match = query.Length == 0 || row.Value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                row.Key.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) matches++;
            }
            modelCount.Text = query.Length == 0 ? total + " 个" : matches + " / " + total;
            AutomationProperties.SetName(modelCount, "找到 " + matches + " 个模型，共 " + total + " 个");
            noMatches.Visibility = matches == 0 ? Visibility.Visible : Visibility.Collapsed;
            CenterNoMatches();
        }
        private void CenterNoMatches()
        {
            if (noMatches.Visibility == Visibility.Visible)
                noMatches.Margin = new Thickness(0, Math.Max(0, (modelScroll.ActualHeight - 70) / 2), 0, 0);
        }

        private void RefreshManagement()
        {
            cancelRemoval = null;
            ClearConnectionTest();
            listedConfiguration = store.Configuration;
            modelRows.Clear();
            modelList.Children.Clear();
            modelList.MinHeight = 0;
            managementMessage.Visibility = Visibility.Collapsed;
            int total = store.Configuration.Connections.Count;
            addConnection.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
            modelSearch.Visibility = testHint.Visibility = total == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (total == 0)
            {
                search.Clear();
                var symbol = Ui.Icon("models", 28);
                symbol.HorizontalAlignment = HorizontalAlignment.Center;
                symbol.Margin = new Thickness(0, 16, 0, 8);
                modelList.Children.Add(symbol);
                var empty = Ui.Text("还没有保存的模型连接", 15);
                empty.FontWeight = FontWeights.SemiBold;
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                modelList.Children.Add(empty);
                var create = Ui.Button("添加第一个模型", (s, e) => NewConnection(), "add");
                create.SetResourceReference(StyleProperty, "PrimaryButton");
                create.FontSize = 13;
                create.Margin = new Thickness(0, 16, 0, 22);
                create.HorizontalAlignment = HorizontalAlignment.Center;
                modelList.Children.Add(create);
                return;
            }
            if (store.Configuration.Active == null)
            {
                var note = Ui.Text("尚未选择当前模型，请点「使用」。", 14, "Muted");
                note.Margin = new Thickness(0, 0, 0, 18);
                modelList.Children.Add(note);
            }
            var connections = store.Configuration.Connections.OrderByDescending(c => c.Id == store.Configuration.CurrentConnectionId)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var connection in connections)
            {
                var card = CreateModelCard(connection);
                modelRows.Add(card, string.Join("\n", connection.Name, connection.Model, Connection.ProviderLabel(connection.Provider), connection.BaseAddress));
                modelList.Children.Add(card);
            }
            modelList.Children.Add(noMatches);
            FilterManagement();
        }

        private Border CreateModelCard(Connection connection)
        {
            string id = connection.Id, label = connection.Name;
            bool active = store.Configuration.CurrentConnectionId == id;
            var row = new StackPanel();
            var heading = new DockPanel();
            row.Children.Add(heading);
            var use = Ui.Button("使用", (s, e) =>
            {
                if (ChangeConnection(() => store.SelectConnection(id))) modelScroll.ScrollToTop();
            });
            StyleModelAction(use, 58);
            use.SetResourceReference(BackgroundProperty, "ModelAction");
            AutomationProperties.SetName(use, "使用 " + label);
            use.ToolTip = "设为当前模型";
            FrameworkElement state = use;
            if (active)
            {
                var currentModel = Ui.IconLabel("check", "当前使用");
                currentModel.Height = 30;
                currentModel.SetResourceReference(TextBlock.ForegroundProperty, "Success");
                currentModel.SetValue(TextBlock.FontSizeProperty, 12.0);
                currentModel.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
                AutomationProperties.SetName(currentModel, "当前使用 " + label);
                state = currentModel;
            }
            state.Margin = new Thickness(12, 0, 0, 0);
            state.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(state, Dock.Right);
            heading.Children.Add(state);
            var connectionName = Ui.Text(label, 15);
            connectionName.ToolTip = label;
            connectionName.FontWeight = FontWeights.SemiBold;
            connectionName.VerticalAlignment = VerticalAlignment.Center;
            connectionName.LineHeight = 22;
            connectionName.MaxHeight = 44;
            connectionName.TextTrimming = TextTrimming.CharacterEllipsis;
            AutomationProperties.SetItemStatus(connectionName, active ? "当前使用" : "");
            heading.Children.Add(connectionName);
            var modelName = Ui.Text(Connection.ProviderLabel(connection.Provider) + "  ·  " + connection.Model, 13, "Muted");
            modelName.ToolTip = modelName.Text;
            modelName.TextWrapping = TextWrapping.NoWrap;
            modelName.TextTrimming = TextTrimming.CharacterEllipsis;
            modelName.Margin = new Thickness(0, 1, 0, 0);
            row.Children.Add(modelName);

            var details = new DockPanel { Margin = new Thickness(0, 7, -4, 0) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
            DockPanel.SetDock(actions, Dock.Right);
            details.Children.Add(actions);
            var endpoint = Ui.Text(new Uri(connection.BaseAddress).Authority, 12, "Muted");
            endpoint.ToolTip = connection.BaseAddress;
            endpoint.TextWrapping = TextWrapping.NoWrap;
            endpoint.TextTrimming = TextTrimming.CharacterEllipsis;
            endpoint.VerticalAlignment = VerticalAlignment.Center;
            details.Children.Add(endpoint);
            row.Children.Add(details);
            var test = new ConnectionTestView("测试", "测试连接 " + label);
            test.Button.Click += (s, e) => TestConnection(test, connection.Clone(), "");
            StyleModelAction(test.Button, 62);
            actions.Children.Add(test.Button);
            var edit = Ui.Button("编辑", (s, e) => EditConnection(id), "edit");
            StyleModelAction(edit, 62);
            AutomationProperties.SetName(edit, "编辑 " + label);
            actions.Children.Add(edit);
            row.Children.Add(test.Feedback);

            var confirmation = new StackPanel { Margin = new Thickness(0, 9, 0, 2), Visibility = Visibility.Collapsed };
            var cancel = Ui.Button("取消", (s, e) => cancelRemoval?.Invoke());
            var remove = Ui.Button("删除 " + label, (s, e) =>
            {
                cancelRemoval?.Invoke();
                ClearConnectionTest();
                test.Clear();
                details.Visibility = Visibility.Collapsed;
                confirmation.Visibility = Visibility.Visible;
                use.IsEnabled = false;
                cancelRemoval = () =>
                {
                    bool restoreFocus = confirmation.IsKeyboardFocusWithin;
                    cancelRemoval = null;
                    confirmation.Visibility = Visibility.Collapsed;
                    details.Visibility = Visibility.Visible;
                    use.IsEnabled = true;
                    if (restoreFocus) ((Button)s).Focus();
                };
                cancel.Focus();
                Reveal(confirmation);
            });
            remove.Content = Ui.Icon("delete", 16);
            remove.SetResourceReference(StyleProperty, "MessageIcon");
            remove.ToolTip = "删除此连接";
            actions.Children.Add(remove);
            var warning = Ui.Text(active ? "删除当前连接和本机 API Key 后，需重新选择模型。" : "要同时删除此连接和本机 API Key 吗？", 13);
            warning.LineHeight = 20;
            confirmation.Children.Add(warning);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 9, 0, 0) };
            StyleModelAction(cancel, 58);
            AutomationProperties.SetName(cancel, "取消删除 " + label);
            var confirm = Ui.Button("确认删除", (s, e) =>
            {
                if (!ChangeConnection(() => store.Remove(id), active)) return;
                formDrafts.Remove(id);
                if (editingId == id) RestoreForm(null);
                if (modelSearch.IsVisible) search.Focus();
            });
            StyleModelAction(confirm, 76);
            confirm.Margin = new Thickness(8, 0, 0, 0);
            confirm.SetResourceReference(BackgroundProperty, "ModelAction");
            confirm.SetResourceReference(ForegroundProperty, "Error");
            AutomationProperties.SetName(confirm, "确认删除 " + label);
            buttons.Children.Add(cancel);
            buttons.Children.Add(confirm);
            confirmation.Children.Add(buttons);
            row.Children.Add(confirmation);

            var card = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(14, 10, 14, 9),
                Margin = new Thickness(0, 0, 0, 9), BorderThickness = new Thickness(1), Child = row };
            card.SetResourceReference(Border.BackgroundProperty, active ? "CurrentModelSurface" : "ModelSurface");
            card.SetResourceReference(Border.BorderBrushProperty, active ? "FieldHoverLine" : "Line");
            return card;
        }

        private static void StyleModelAction(Button button, double width)
        {
            button.FontSize = 13;
            button.MinHeight = button.Height = 30;
            button.MinWidth = width;
            button.Padding = new Thickness(6, 2, 6, 2);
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
                ShowManagementMessage("操作未完成，请检查本机配置及 Windows 凭据管理器后重试。", true);
                return false;
            }
        }
        private void ShowManagementMessage(string message, bool failed = false)
        {
            managementMessage.Text = message;
            managementMessage.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Error" : "Muted");
            managementMessage.Visibility = Visibility.Visible;
        }

        private StackPanel Field(string label, Control control, string hint = null, TextBlock note = null)
        {
            AutomationProperties.SetName(control, label);
            var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            fields.Add(control, panel);
            var heading = new DockPanel { Margin = new Thickness(1, 0, 0, 6) };
            var caption = new Label { Content = label, Target = control, Padding = new Thickness(0), FontSize = 13, FontWeight = FontWeights.SemiBold };
            caption.SetResourceReference(ForegroundProperty, "Ink");
            heading.Children.Add(caption);
            if (note != null)
            {
                note.Margin = new Thickness(12, 0, 1, 0);
                note.TextAlignment = TextAlignment.Right;
                note.VerticalAlignment = VerticalAlignment.Center;
                note.TextWrapping = TextWrapping.NoWrap;
                note.TextTrimming = TextTrimming.CharacterEllipsis;
                heading.Children.Add(note);
            }
            panel.Children.Add(heading);
            panel.Children.Add(hint == null ? (UIElement)control : Ui.HintBox((TextBox)control, hint));
            return panel;
        }
        private void ShowFieldError(ConnectionInputException failure)
        {
            ClearFieldError();
            invalidField = failure.Field == ConnectionField.Name ? name :
                failure.Field == ConnectionField.Address ? address :
                failure.Field == ConnectionField.Model ? model : (Control)password;
            fieldError.Text = failure.Message;
            var panel = fields[invalidField];
            invalidField.SetResourceReference(BorderBrushProperty, "Error");
            AutomationProperties.SetItemStatus(invalidField, failure.Message);
            panel.Children.Add(fieldError);
            invalidField.Focus();
            Reveal(panel);
        }
        private void ClearFieldError()
        {
            if (invalidField == null) return;
            fields[invalidField].Children.Remove(fieldError);
            invalidField.ClearValue(BorderBrushProperty);
            invalidField.ClearValue(AutomationProperties.ItemStatusProperty);
            invalidField = null;
        }
        private void LoadProvider()
        {
            ClearConnectionTest();
            ClearFieldError();
            loading = true;
            var connection = drafts[current];
            address.Text = connection.BaseAddress;
            model.Text = connection.Model;
            password.Password = keys[current];
            customField.Visibility = current == Provider.Custom ? Visibility.Visible : Visibility.Collapsed;
            host.Visibility = current == Provider.Custom ? Visibility.Collapsed : Visibility.Visible;
            host.Text = current == Provider.Custom ? "" : "发送至 " + new Uri(Connection.DefaultAddress(current)).Host;
            host.ToolTip = host.Text;
            UpdateSaveLabel();
            error.Visibility = Visibility.Collapsed;
            loading = false;
            UpdateKeyHint();
        }
        private void UpdateSaveLabel()
        {
            string label = editingId != null && editingId == store.Configuration.CurrentConnectionId ? "保存修改" : "保存并使用";
            save.Content = label;
            AutomationProperties.SetName(save, label);
        }
        private void ClearFormFeedback(Control field)
        {
            if (loading) return;
            if (invalidField == field || (field == address && invalidField == password)) ClearFieldError();
            error.Visibility = Visibility.Collapsed;
            if (field != name) ClearConnectionTest();
        }
        private void UpdateKeyHint()
        {
            try
            {
                var connection = new Connection { Id = editingId, Provider = current, BaseAddress = address.Text };
                bool saved = store.HasKey(connection);
                keyHint.Text = saved ? "已保存 Key，留空可继续使用。" : "Key 仅保存在本机 Windows 凭据管理器中。";
            }
            catch (ArgumentException) { keyHint.Text = "新地址需要单独填写 Key。"; }
            catch (Win32Exception) { keyHint.Text = "Windows 凭据暂时不可读，请重新填写 Key。"; }
        }
        private void OnSave(object sender, RoutedEventArgs args)
        {
            ClearConnectionTest();
            ClearFieldError();
            error.Visibility = Visibility.Collapsed;
            try
            {
                var previous = store.Configuration.Active;
                string enteredKey = password.Password;
                string warning = store.Save(new Connection { Id = editingId, Name = name.Text, Provider = current, BaseAddress = address.Text, Model = model.Text }, enteredKey);
                var saved = store.Configuration.Active;
                bool modelChanged = previous == null || previous.CredentialTarget != saved.CredentialTarget ||
                    previous.Model != saved.Model || !string.IsNullOrWhiteSpace(enteredKey);
                formDrafts.Remove(editingId ?? "");
                RestoreForm(null);
                search.Clear();
                DisplayPage(true);
                modelScroll.ScrollToTop();
                ShowManagementMessage(warning ?? "已保存“" + saved.Name + "”，已设为当前模型。", warning != null);
                var handler = ConnectionChanged;
                if (handler != null) handler(modelChanged);
            }
            catch (ConnectionInputException exception) { ShowFieldError(exception); }
            catch (ArgumentException exception) { ShowError(exception.Message); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is Win32Exception)
            { ShowError("保存失败，原连接未更改。请检查本机配置目录及 Windows 凭据管理器后重试。"); }
        }
        private async void TestConnection(ConnectionTestView view, Connection connection, string password)
        {
            if (cancelRemoval != null) cancelRemoval();
            if (activeTest == view) { CancelConnectionTest(); return; }
            CancelConnectionTest();
            if (view == formTest)
            {
                error.Visibility = Visibility.Collapsed;
                if (invalidField != name) ClearFieldError();
                formTest.Clear();
            }
            string key;
            try { connection.Validate(); key = store.ReadKey(connection, password); }
            catch (ConnectionInputException failure) when (view == formTest) { ShowFieldError(failure); return; }
            catch (ArgumentException failure) { view.Show(failure.Message, failed: true); return; }
            catch (Win32Exception) { view.Show("Windows 凭据暂时不可读，请重新填写 Key 后测试。", failed: true); return; }
            var request = new CancellationTokenSource();
            pendingTest = request;
            activeTest = view;
            view.Show("正在测试模型响应…", busy: true);
            try
            {
                if (testClient == null) testClient = new ModelClient();
                await testClient.TestConnectionAsync(connection, key, request.Token);
                if (pendingTest == request) view.Show("连接成功，已收到模型回复。", succeeded: true);
            }
            catch (OperationCanceledException) { if (pendingTest == request) view.Show("测试已取消。"); }
            catch (ModelException failure) { if (pendingTest == request) view.Show(failure.Message, failed: true); }
            finally
            {
                if (pendingTest == request) { pendingTest = null; activeTest = null; }
                request.Dispose();
            }
        }
        private void CancelConnectionTest()
        {
            if (pendingTest == null) return;
            var request = pendingTest;
            pendingTest = null;
            activeTest.Show("测试已取消。");
            activeTest = null;
            request.Cancel();
        }
        private void ClearConnectionTest()
        {
            var previous = activeTest;
            CancelConnectionTest();
            if (previous != null) previous.Clear();
            formTest.Clear();
        }
        internal void ShowError(string text) { error.Text = text; error.Visibility = Visibility.Visible; }
    }
}
