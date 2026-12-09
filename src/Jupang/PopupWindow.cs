using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Jupang
{
    internal sealed class PopupWindow : Window
    {
        private sealed class LanguageItem
        {
            internal TranslationTarget Target;
            public override string ToString() { return TranslationLanguages.Name(Target); }
        }
        private readonly Grid result = new Grid();
        private readonly TextBlock answer = Ui.Text("", 14);
        private readonly TextBlock error = Ui.Text("", 13, "Muted");
        private readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(16, 12, 16, 12) };
        private readonly Button copy, recovery, regenerate;
        private readonly StackPanel translationText = new StackPanel(), conversation = new StackPanel();
        private readonly List<ReplyView> replies = new List<ReplyView>();
        private readonly Grid composer = new Grid { Margin = new Thickness(12, 4, 12, 12) };
        private readonly TextBox question = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 36, MaxHeight = 84, FontSize = 13, Padding = new Thickness(10, 7, 10, 7), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock composerError = Ui.Text("", 12, "Error");
        private readonly Button send;
        private readonly Button[] tabs = new Button[2];
        private readonly Button pin;
        private readonly Grid languageRow = new Grid { Margin = new Thickness(16, 8, 16, 0) };
        private readonly ComboBox language = new ComboBox { Width = 144, Height = 30, MinHeight = 30, FontSize = 13, Padding = new Thickness(9, 3, 27, 3) };
        private SelectionSnapshot selection;
        private bool positioning, loadingLanguage;
        private bool generating, canAsk, moving, userMoved, conversationExpanded;
        private NativeMethods.Rect moveStart;
        private TextAction currentAction;
        private string copyText = "";
        private string languageWarning;
        private int? confirmingRegeneration;
        internal bool IsPinned { get; private set; }
        internal TranslationTarget TargetLanguage { get; private set; }
        public event Action<TextAction> ActionRequested;
        public event Action<TranslationTarget> TranslationTargetRequested;
        public event Action RetryRequested, SettingsRequested, Dismissed;
        public event Action<string> QuestionSubmitted;
        public event Action<int> RegenerateRequested;
        public event Action StopRequested;
        internal event Action PinChanged;
        internal event Action<long> Presented;

        private sealed class ReplyView
        {
            internal TextBlock Body, Error;
            internal Button Copy, Recovery, Regenerate;
            internal StackPanel Confirmation;
            internal TextBlock ConfirmationText;
        }

        internal PopupWindow(TranslationTarget target = TranslationTarget.Automatic)
        {
            Title = "句旁";
            Ui.PrepareWindow(this);
            Topmost = true;
            ShowActivated = false;
            Width = 320;
            SizeToContent = SizeToContent.Manual;
            Height = 200;
            var frame = new Border { Padding = new Thickness(1), Child = result };
            frame.SetResourceReference(Border.BackgroundProperty, "WindowSurface");
            Content = frame;
            result.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var dragHandle = new Thumb();
            dragHandle.SetResourceReference(StyleProperty, "CardDragHandle");
            AutomationProperties.SetName(dragHandle, "拖动卡片");
            dragHandle.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                e.Handled = true;
                DragMove();
                Place();
            };
            result.Children.Add(dragHandle);
            var head = new Grid { Margin = new Thickness(10, 0, 10, 0), Background = Brushes.Transparent };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var segments = new StackPanel { Orientation = Orientation.Horizontal };
            var segmentFrame = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(2), Child = segments };
            segmentFrame.SetResourceReference(Border.BackgroundProperty, "SegmentTrack");
            for (int i = 0; i < 2; i++)
            {
                int index = i;
                var tab = Ui.Button(i == 0 ? "翻译" : "解释", (s, e) => Request((TextAction)index));
                tab.Width = 52;
                tab.Height = tab.MinHeight = 26;
                tab.FontSize = 13;
                tab.Padding = new Thickness(6, 1, 6, 1);
                tabs[i] = tab;
                segments.Children.Add(tab);
            }
            head.Children.Add(segmentFrame);
            pin = Ui.CloseButton("置顶卡片", (s, e) => SetPinned(!IsPinned));
            pin.Width = pin.Height = pin.MinHeight = 24;
            pin.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(pin, 2);
            head.Children.Add(pin);
            head.MouseLeftButtonDown += (s, e) =>
            {
                if (IsPinned && e.LeftButton == MouseButtonState.Pressed && !pin.IsMouseOver && !tabs[0].IsMouseOver && !tabs[1].IsMouseOver)
                { DragMove(); Place(); e.Handled = true; }
            };
            Grid.SetRow(head, 1);
            result.Children.Add(head);
            languageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            languageRow.ColumnDefinitions.Add(new ColumnDefinition());
            languageRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sourceLanguage = Ui.Text("自动识别", 13, "Muted");
            sourceLanguage.VerticalAlignment = VerticalAlignment.Center;
            languageRow.Children.Add(sourceLanguage);
            var direction = Ui.Text("→", 15, "Muted");
            direction.HorizontalAlignment = HorizontalAlignment.Center;
            direction.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(direction, 1);
            languageRow.Children.Add(direction);
            foreach (TranslationTarget value in Enum.GetValues(typeof(TranslationTarget))) language.Items.Add(new LanguageItem { Target = value });
            language.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "PopupLanguageItem");
            AutomationProperties.SetName(language, "翻译目标语言");
            SetTranslationTarget(target);
            language.SelectionChanged += (s, e) =>
            {
                if (loadingLanguage || language.SelectedItem == null) return;
                TargetLanguage = ((LanguageItem)language.SelectedItem).Target;
                languageWarning = null;
                var handler = TranslationTargetRequested;
                if (handler != null) handler(TargetLanguage);
            };
            Grid.SetColumn(language, 2);
            languageRow.Children.Add(language);
            Grid.SetRow(languageRow, 2);
            result.Children.Add(languageRow);
            var text = new StackPanel();
            answer.LineHeight = 22;
            scroll.SetResourceReference(StyleProperty, "ReadingScroll");
            translationText.Children.Add(answer);
            error.Margin = new Thickness(0, 6, 0, 0);
            translationText.Children.Add(error);
            text.Children.Add(translationText);
            text.Children.Add(conversation);
            scroll.Content = text;
            Grid.SetRow(scroll, 3);
            result.Children.Add(scroll);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-3, 12, 0, 0) };
            copy = Ui.Button("复制", OnCopy);
            ResetCopy(copy);
            copy.SetResourceReference(StyleProperty, "MessageIcon");
            actions.Children.Add(copy);
            regenerate = Ui.Button("重新生成翻译", (s, e) => { var handler = RetryRequested; if (handler != null) handler(); });
            regenerate.Content = Ui.Icon("regenerate", 16);
            regenerate.SetResourceReference(StyleProperty, "MessageIcon");
            regenerate.Margin = new Thickness(4, 0, 0, 0);
            actions.Children.Add(regenerate);
            recovery = Ui.Button("重试", (s, e) => { if (recovery.Tag is bool && (bool)recovery.Tag) { var handler = SettingsRequested; if (handler != null) handler(); } else { var handler = RetryRequested; if (handler != null) handler(); } });
            recovery.SetResourceReference(StyleProperty, "MessageAction");
            recovery.SetResourceReference(ForegroundProperty, "AccentInk");
            actions.Children.Add(recovery);
            translationText.Children.Add(actions);
            composer.ColumnDefinitions.Add(new ColumnDefinition());
            composer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            composer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            composer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var input = new Grid();
            input.Children.Add(question);
            AutomationProperties.SetName(question, "继续追问");
            var placeholder = Ui.Text("继续问这段文字…", 13, "Muted");
            placeholder.Margin = new Thickness(11, 8, 11, 8);
            placeholder.IsHitTestVisible = false;
            input.Children.Add(placeholder);
            question.TextChanged += (s, e) =>
            {
                placeholder.Visibility = question.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                composerError.Visibility = Visibility.Collapsed;
                UpdateSend();
            };
            question.SizeChanged += (s, e) => { if (currentAction == TextAction.Explain) Place(); };
            question.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    e.Handled = true;
                    if (!generating && send.IsEnabled) SubmitQuestion();
                }
            };
            composer.Children.Add(input);
            send = Ui.Button("发送", (s, e) =>
            {
                if (generating) { var handler = StopRequested; if (handler != null) handler(); }
                else SubmitQuestion();
            });
            send.SetResourceReference(StyleProperty, "PrimaryButton");
            send.MinWidth = 48;
            send.Height = send.MinHeight = 30;
            send.FontSize = 13;
            send.Padding = new Thickness(8, 3, 8, 3);
            send.Margin = new Thickness(6, 0, 0, 3);
            send.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(send, 1);
            composer.Children.Add(send);
            composerError.Margin = new Thickness(0, 6, 0, 0);
            composerError.Visibility = Visibility.Collapsed;
            Grid.SetRow(composerError, 1);
            Grid.SetColumnSpan(composerError, 2);
            composer.Children.Add(composerError);
            Grid.SetRow(composer, 4);
            result.Children.Add(composer);
            SourceInitialized += (s, e) =>
            {
                NativeMethods.StyleWindow(this, true);
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(WindowMessage);
            };
            SizeChanged += (s, e) => { if (IsVisible && !moving) Place(); };
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Place));
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; } };
            Deactivated += (s, e) =>
            {
                Dispatcher.BeginInvoke(new Action(() => { if (IsVisible && !NativeMethods.IsOurWindow(NativeMethods.GetForegroundWindow())) DismissIfUnpinned(); }));
            };
            Closed += (s, e) => CompositionTarget.Rendering -= NotifyPresentation;
            Reset();
        }

        private IntPtr WindowMessage(IntPtr handle, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            if (message == 0x0231) // WM_ENTERSIZEMOVE
            {
                moving = true;
                NativeMethods.GetWindowRect(handle, out moveStart);
            }
            if (message == 0x0232) // WM_EXITSIZEMOVE
            {
                moving = false;
                NativeMethods.Rect bounds;
                NativeMethods.GetWindowRect(handle, out bounds);
                if (bounds.Left != moveStart.Left || bounds.Top != moveStart.Top) userMoved = true;
                Place();
            }
            return IntPtr.Zero;
        }
        private void SetActionView(TextAction action)
        {
            if (action != currentAction) HideRegenerationConfirmation();
            currentAction = action;
            result.Visibility = Visibility.Visible;
            bool explain = action == TextAction.Explain;
            languageRow.Visibility = explain ? Visibility.Collapsed : Visibility.Visible;
            translationText.Visibility = explain ? Visibility.Collapsed : Visibility.Visible;
            conversation.Visibility = composer.Visibility = explain ? Visibility.Visible : Visibility.Collapsed;
        }
        private void Request(TextAction action)
        {
            SetActionView(action);
            NativeMethods.StyleWindow(this, false);
            Activate();
            tabs[(int)action].Focus();
            Place();
            var handler = ActionRequested;
            if (handler != null) handler(action);
        }
        private void OnCopy(object sender, RoutedEventArgs args)
        {
            if (copyText.Length == 0) return;
            CopyResult(copy, copyText);
        }
        private void Reset()
        {
            SetPinned(false);
            userMoved = moving = generating = canAsk = conversationExpanded = false;
            confirmingRegeneration = null;
            MinWidth = MinHeight = 0;
            MaxWidth = MaxHeight = double.PositiveInfinity;
            ResizeMode = ResizeMode.NoResize;
            System.Windows.Shell.WindowChrome.GetWindowChrome(this).ResizeBorderThickness = new Thickness(0);
            conversation.Children.Clear();
            replies.Clear();
            question.Clear();
            composerError.Visibility = Visibility.Collapsed;
            answer.Text = error.Text = copyText = "";
            ResetCopy(copy);
            Width = 320;
            Height = 200;
        }
        internal void ShowSelection(SelectionSnapshot snapshot, TextAction action = TextAction.Translate)
        {
            if (IsPinned) return;
            selection = snapshot;
            Reset();
            SetActionView(action);
            new WindowInteropHelper(this).EnsureHandle();
            NativeMethods.StyleWindow(this, true);
            // Move the hidden HWND first so WPF uses the target monitor's DPI when shown.
            NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), (int)snapshot.Release.X, (int)snapshot.Release.Y, 0, 0, 0x11);
            CompositionTarget.Rendering -= NotifyPresentation;
            CompositionTarget.Rendering += NotifyPresentation;
            Show();
            UpdateLayout();
            Place();
        }
        private void NotifyPresentation(object sender, EventArgs args)
        {
            CompositionTarget.Rendering -= NotifyPresentation;
            var snapshot = selection;
            // Run after this render, before the deferred model initialization.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
            {
                if (snapshot == selection && IsVisible)
                {
                    var handler = Presented;
                    if (handler != null) handler(snapshot.Gesture);
                }
            }));
        }
        internal void Render(Answer state)
        {
            if (state == null) return;
            bool actionChanged = currentAction != state.Action;
            SetActionView(state.Action);
            if (state.Action == TextAction.Translate) SetTranslationTarget(state.Target);
            for (int i = 0; i < 2; i++)
            {
                bool selected = (int)state.Action == i;
                tabs[i].FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                tabs[i].SetResourceReference(BackgroundProperty, selected ? "Selection" : "TransparentBrush");
                tabs[i].SetResourceReference(BorderBrushProperty, selected ? "SelectionLine" : "TransparentBrush");
                tabs[i].SetResourceReference(ForegroundProperty, selected ? "SelectionInk" : "Muted");
                AutomationProperties.SetItemStatus(tabs[i], selected ? "当前动作" : "");
            }
            bool bottom = scroll.ScrollableHeight - scroll.VerticalOffset < 24;
            if (state.Action == TextAction.Explain)
            {
                var turns = state.Explanation ?? new List<ExplanationTurn> { new ExplanationTurn { Text = state.Text, Error = state.Error, Status = state.Status, OpenSettings = state.OpenSettings } };
                bool newTurn = replies.Count != turns.Count;
                if (turns.Count < replies.Count) { conversation.Children.Clear(); replies.Clear(); }
                while (replies.Count < turns.Count) AddReply(turns[replies.Count], replies.Count);
                generating = state.Status == AnswerStatus.Waiting || state.Status == AnswerStatus.Streaming;
                if (generating || newTurn) HideRegenerationConfirmation();
                for (int i = 0; i < turns.Count; i++)
                {
                    if (turns[i].Question != null) conversationExpanded = true;
                    UpdateReply(replies[i], turns[i], !generating);
                }
                canAsk = state.Status == AnswerStatus.Complete;
                UpdateSend();
                UpdateLayout();
                Place();
                if (bottom || newTurn || actionChanged) scroll.ScrollToEnd();
                return;
            }
            answer.Text = state.Text.Length > 0 ? state.Text : state.Status == AnswerStatus.Waiting ? (state.Action == TextAction.Translate ? "正在翻译…" : "正在解释…") : "";
            answer.SetResourceReference(TextBlock.ForegroundProperty, state.Text.Length == 0 ? "Muted" : "Ink");
            error.Text = state.Error ?? (state.Action == TextAction.Translate ? languageWarning : null) ?? "";
            error.Visibility = error.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            recovery.Visibility = state.Status == AnswerStatus.Error ? Visibility.Visible : Visibility.Collapsed;
            recovery.Tag = state.OpenSettings;
            recovery.Content = state.OpenSettings ? "打开设置" : "重试";
            AutomationProperties.SetName(recovery, (string)recovery.Content);
            if (copyText != state.Text) { copyText = state.Text; ResetCopy(copy); }
            copy.IsEnabled = copyText.Length > 0;
            copy.Visibility = copyText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            regenerate.Visibility = state.Status == AnswerStatus.Error ? Visibility.Collapsed : Visibility.Visible;
            regenerate.IsEnabled = state.Status == AnswerStatus.Complete;
            UpdateLayout();
            Place();
            if (bottom) scroll.ScrollToEnd();
        }

        private void AddReply(ExplanationTurn turn, int index)
        {
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            if (turn.Question != null)
            {
                var prompt = Ui.Text(turn.Question, 14);
                prompt.LineHeight = 22;
                var bubble = new Border { Child = prompt, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(24, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Right };
                bubble.SetResourceReference(Border.BackgroundProperty, "Secondary");
                row.Children.Add(bubble);
            }
            var body = Ui.Text("", 14);
            body.LineHeight = 22;
            row.Children.Add(body);
            var failure = Ui.Text("", 13, "Muted");
            failure.Margin = new Thickness(0, 6, 0, 0);
            row.Children.Add(failure);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-3, 2, 0, 0) };
            var copyReply = Ui.Button("复制第 " + (index + 1) + " 条回答", (s, e) =>
            {
                var button = (Button)s;
                CopyResult(button, (string)button.Tag);
            });
            ResetCopy(copyReply);
            copyReply.SetResourceReference(StyleProperty, "MessageIcon");
            actions.Children.Add(copyReply);
            var regenerateReply = Ui.Button("重新生成第 " + (index + 1) + " 条回答", (s, e) => RequestRegeneration(index));
            regenerateReply.Content = Ui.Icon("regenerate", 16);
            regenerateReply.SetResourceReference(StyleProperty, "MessageIcon");
            regenerateReply.Margin = new Thickness(4, 0, 0, 0);
            actions.Children.Add(regenerateReply);
            var retry = Ui.Button("重试", (s, e) =>
            {
                var button = (Button)s;
                var handler = button.Tag is bool && (bool)button.Tag ? SettingsRequested : RetryRequested;
                if (handler != null) handler();
            });
            retry.SetResourceReference(StyleProperty, "MessageAction");
            retry.SetResourceReference(ForegroundProperty, "AccentInk");
            actions.Children.Add(retry);
            row.Children.Add(actions);
            var confirmation = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
            var confirmationText = Ui.Text("", 12, "Muted");
            confirmation.Children.Add(confirmationText);
            var choices = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-3, 2, 0, 0) };
            var confirm = Ui.Button("确认重新生成第 " + (index + 1) + " 条回答", (s, e) => RegenerateReply(index));
            confirm.Content = "继续生成";
            confirm.SetResourceReference(StyleProperty, "MessageAction");
            confirm.SetResourceReference(ForegroundProperty, "AccentInk");
            var cancel = Ui.Button("取消重新生成", (s, e) => { HideRegenerationConfirmation(); Place(); });
            cancel.Content = "取消";
            cancel.SetResourceReference(StyleProperty, "MessageAction");
            choices.Children.Add(confirm);
            choices.Children.Add(cancel);
            confirmation.Children.Add(choices);
            row.Children.Add(confirmation);
            conversation.Children.Add(row);
            replies.Add(new ReplyView { Body = body, Error = failure, Copy = copyReply, Recovery = retry,
                Regenerate = regenerateReply, Confirmation = confirmation, ConfirmationText = confirmationText });
        }

        private static void UpdateReply(ReplyView view, ExplanationTurn turn, bool idle)
        {
            view.Body.Text = turn.Text.Length > 0 ? turn.Text : turn.Status == AnswerStatus.Waiting ? "正在解释…" : "";
            view.Body.SetResourceReference(TextBlock.ForegroundProperty, turn.Text.Length == 0 ? "Muted" : "Ink");
            view.Error.Text = turn.Error ?? "";
            view.Error.Visibility = string.IsNullOrEmpty(turn.Error) ? Visibility.Collapsed : Visibility.Visible;
            view.Copy.Visibility = turn.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (!Equals(view.Copy.Tag, turn.Text))
            {
                view.Copy.Tag = turn.Text;
                ResetCopy(view.Copy);
            }
            view.Regenerate.Visibility = turn.Status == AnswerStatus.Complete ? Visibility.Visible : Visibility.Collapsed;
            view.Regenerate.IsEnabled = idle;
            view.Recovery.Visibility = turn.Status == AnswerStatus.Error ? Visibility.Visible : Visibility.Collapsed;
            view.Recovery.Content = turn.OpenSettings ? "打开设置" : "重试";
            view.Recovery.Tag = turn.OpenSettings;
            AutomationProperties.SetName(view.Recovery, (string)view.Recovery.Content);
        }

        private static void ResetCopy(Button button)
        {
            button.Content = Ui.Icon("copy", 16);
            AutomationProperties.SetItemStatus(button, "");
        }

        private static void CopyResult(Button button, string text)
        {
            try
            {
                Ui.CopyText(text);
                button.Content = Ui.Icon("check", 16);
                AutomationProperties.SetItemStatus(button, "已复制");
            }
            catch (ExternalException)
            {
                var icon = Ui.Icon("warning", 16);
                icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Error");
                button.Content = icon;
                AutomationProperties.SetItemStatus(button, "复制失败");
            }
        }

        private void RequestRegeneration(int index)
        {
            if (generating) return;
            HideRegenerationConfirmation();
            int following = replies.Count - index - 1;
            if (following == 0) { RegenerateReply(index); return; }
            confirmingRegeneration = index;
            replies[index].ConfirmationText.Text = "将清除这之后的 " + following + " 轮问答。";
            replies[index].Confirmation.Visibility = Visibility.Visible;
            replies[index].Confirmation.BringIntoView();
        }

        private void RegenerateReply(int index)
        {
            if (generating || (index < replies.Count - 1 && confirmingRegeneration != index)) return;
            HideRegenerationConfirmation();
            var handler = RegenerateRequested;
            if (handler != null) handler(index);
        }

        private void HideRegenerationConfirmation()
        {
            confirmingRegeneration = null;
            foreach (var reply in replies) reply.Confirmation.Visibility = Visibility.Collapsed;
        }

        private void SubmitQuestion()
        {
            if (!canAsk || string.IsNullOrWhiteSpace(question.Text)) return;
            var handler = QuestionSubmitted;
            if (handler != null) handler(question.Text);
        }

        private void UpdateSend()
        {
            if (send == null) return;
            send.Content = generating ? "停止" : "发送";
            AutomationProperties.SetName(send, (string)send.Content);
            send.IsEnabled = generating || (canAsk && !string.IsNullOrWhiteSpace(question.Text));
        }

        internal void ClearQuestion() { question.Clear(); composerError.Visibility = Visibility.Collapsed; Place(); }
        internal void ShowComposerError(string message) { composerError.Text = message; composerError.Visibility = Visibility.Visible; Place(); }
        internal void ShowConfigurationNeeded(TextAction action, bool saved = false, TranslationTarget target = TranslationTarget.Automatic)
        {
            Render(new Answer { Action = action, Target = target, Status = AnswerStatus.Error, Error = saved ? "连接已更新，请再点一次动作发送这段选区。" : "先连接模型，再点一次动作发送这段选区。", OpenSettings = !saved });
            if (saved)
            {
                recovery.Visibility = Visibility.Collapsed;
                if (action == TextAction.Explain && replies.Count > 0) replies[replies.Count - 1].Recovery.Visibility = Visibility.Collapsed;
            }
        }
        private void Place()
        {
            if (selection == null || positioning || moving) return;
            positioning = true;
            try
            {
                NativeMethods.Rect currentBounds;
                NativeMethods.GetWindowRect(new WindowInteropHelper(this).Handle, out currentBounds);
                bool manual = IsPinned || userMoved;
                Point position = manual ? new Point(currentBounds.Left, currentBounds.Top) : selection.Release;
                double scale = NativeMethods.MonitorScale(position);
                Rect work = NativeMethods.WorkArea(position);
                bool dialog = currentAction == TextAction.Explain && conversationExpanded;
                double preferredWidth = currentAction == TextAction.Explain ? 420 : 320;
                double width = Math.Min(preferredWidth, work.Width / scale);
                MinWidth = Math.Min(300, work.Width / scale);
                MinHeight = Math.Min(200, work.Height / scale);
                MaxWidth = work.Width / scale;
                MaxHeight = work.Height / scale;
                Width = width;
                var protectedArea = selection.Exclusion.IsEmpty ? selection.Anchor : selection.Exclusion;
                double top = protectedArea.IsEmpty ? selection.Release.Y : protectedArea.Top;
                double bottom = protectedArea.IsEmpty ? selection.Release.Y : protectedArea.Bottom;
                double availableHeight = IsPinned ? (work.Bottom - position.Y) / scale : Math.Max(top - work.Top, work.Bottom - bottom) / scale - 8;
                double maxHeight = Math.Min(work.Height / scale, Math.Max(IsPinned ? 180 : 100, availableHeight));
                bool fixedHeight = dialog;
                double autoHeight = currentAction == TextAction.Explain ? Math.Min(320, maxHeight) : maxHeight;
                if (composer.Visibility == Visibility.Visible) composer.Measure(new Size(Math.Max(0, width - 2), double.PositiveInfinity));
                double chromeHeight = 48 + (languageRow.Visibility == Visibility.Visible ? 38 : 0) + (composer.Visibility == Visibility.Visible ? composer.DesiredSize.Height : 0);
                result.RowDefinitions[3].Height = fixedHeight ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
                scroll.MaxHeight = fixedHeight ? double.PositiveInfinity : Math.Max(28, Math.Min(340, autoHeight - chromeHeight));
                var content = (FrameworkElement)Content;
                content.Measure(new Size(width, fixedHeight ? maxHeight : autoHeight));
                Height = Math.Max(MinHeight, fixedHeight ? Math.Min(380, maxHeight) : Math.Min(autoHeight, content.DesiredSize.Height));
                UpdateLayout();
                var rect = manual
                    ? new Rect(Math.Max(work.Left, Math.Min(position.X, work.Right - width * scale)), Math.Max(work.Top, Math.Min(position.Y, work.Bottom - Height * scale)), width * scale, Height * scale)
                    : Placement.Calculate(selection.Anchor, selection.Release, work, new Size(width, Height), scale, selection.Exclusion);
                NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), (int)Math.Round(rect.X), (int)Math.Round(rect.Y), (int)Math.Ceiling(rect.Width), (int)Math.Ceiling(rect.Height), 0x10);
            }
            finally { positioning = false; }
        }
        internal void SetTranslationTarget(TranslationTarget target)
        {
            loadingLanguage = true;
            TargetLanguage = target;
            foreach (LanguageItem item in language.Items) if (item.Target == target) { language.SelectedItem = item; break; }
            loadingLanguage = false;
        }
        internal void ShowLanguageSaveWarning(bool failed)
        {
            languageWarning = failed ? "本次语言选择已生效，但未能保存；下次启动会恢复原选择。" : null;
        }
        private void SetPinned(bool value)
        {
            IsPinned = value;
            AutomationProperties.SetName(pin, value ? "取消置顶" : "置顶卡片");
            AutomationProperties.SetItemStatus(pin, value ? "已置顶" : "未置顶");
            pin.SetResourceReference(BackgroundProperty, value ? "Selection" : "Secondary");
            var icon = Ui.Icon("pin", 18);
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, value ? "SelectionInk" : "Ink");
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            icon.RenderTransform = new RotateTransform(value ? 0 : 35);
            pin.Content = icon;
            var handler = PinChanged;
            if (handler != null) handler();
        }
        internal void DismissIfUnpinned()
        {
            if (!IsPinned) Dismiss();
        }
        internal void Dismiss()
        {
            CompositionTarget.Rendering -= NotifyPresentation;
            Hide();
            selection = null;
            Reset();
            var handler = Dismissed;
            if (handler != null) handler();
        }
    }
}
