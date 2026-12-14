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
using System.Windows.Threading;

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
        private readonly TextBox answer = ReadingText("译文");
        private readonly TextBlock error = Ui.Text("", 13, "Muted");
        private readonly FrameworkElement translationLoading = Ui.Loading("正在翻译…");
        private readonly LoadingIndicator translationStreaming = new LoadingIndicator();
        private readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(16, 12, 16, 6) };
        private readonly Button originalToggle, copyOriginal;
        private readonly Border originalPanel = new Border { Visibility = Visibility.Collapsed, Margin = new Thickness(16, 10, 16, 1),
            BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(10, 0, 0, 0) };
        private readonly ScrollViewer originalScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 2, 5, 2), MaxHeight = 88 };
        private readonly TextBox original = ReadingText("选区原文");
        private readonly RotateTransform originalArrow = new RotateTransform();
        private readonly Button copy, recovery, regenerate, stopTranslation;
        private readonly StackPanel translationText = new StackPanel(), conversation = new StackPanel();
        private readonly StackPanel translationFooter = new StackPanel { Margin = new Thickness(16, 2, 16, 10) };
        private readonly Dictionary<Tuple<TextAction, TranslationTarget>, double> readingPositions = new Dictionary<Tuple<TextAction, TranslationTarget>, double>();
        private Tuple<TextAction, TranslationTarget> displayedPage;
        private readonly List<ReplyView> replies = new List<ReplyView>();
        private readonly Grid composer = new Grid { Margin = new Thickness(16, 6, 16, 14) };
        private readonly TextBox question = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 38, MaxHeight = 96, FontSize = 14, Padding = new Thickness(10, 7, 10, 7), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private readonly TextBlock composerError = Ui.Text("", 12, "Error");
        private readonly Button send, stopAnswer;
        private readonly Button[] tabs = new Button[2];
        private readonly Button pin, latest;
        private readonly TextBlock sizeHint = Ui.Text("", 12, "Muted");
        private readonly DispatcherTimer sizeHintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        private readonly ContextMenu readingMenu = new ContextMenu();
        private int readingSize, zoomDelta;
        private double readingLine;
        private readonly Grid languageRow = new Grid { Margin = new Thickness(16, 8, 16, 0) };
        private readonly ComboBox language = new ComboBox { Width = 144, Height = 32, MinHeight = 32, FontSize = 13, Padding = new Thickness(11, 3, 27, 3) };
        private readonly RowDefinition readingRow = new RowDefinition { Height = GridLength.Auto };
        private SelectionSnapshot selection;
        private bool positioning, loadingLanguage;
        private bool generating, canAsk, questionTooLong, moving, userMoved, conversationExpanded;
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
        internal event Action<int> ReadingSizeChanged;

        private sealed class ReplyView
        {
            internal TextBox Body;
            internal string Question;
            internal TextBlock Error;
            internal FrameworkElement Waiting;
            internal LoadingIndicator Streaming;
            internal Button Copy, Recovery, Regenerate;
            internal FrameworkElement Confirmation;
            internal Button Cancel;
            internal TextBlock ConfirmationText;
        }

        internal PopupWindow(TranslationTarget target = TranslationTarget.Automatic, int fontSize = ConnectionConfiguration.DefaultReadingSize)
        {
            Title = "句旁";
            Ui.PrepareWindow(this);
            Topmost = true;
            // Show without stealing the source selection, but allow clicks to activate text input.
            ShowActivated = false;
            Width = 320;
            SizeToContent = SizeToContent.Manual;
            Height = 176;
            var frame = new Border { Padding = new Thickness(1), Child = result };
            ConfigureReadingMenu();
            frame.SetResourceReference(Border.BackgroundProperty, "WindowSurface");
            Content = frame;
            result.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            result.RowDefinitions.Add(readingRow);
            result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var dragHandle = new Thumb();
            dragHandle.SetResourceReference(StyleProperty, "CardDragHandle");
            AutomationProperties.SetName(dragHandle, "拖动卡片");
            dragHandle.ToolTip = "拖动卡片";
            dragHandle.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                e.Handled = true;
                DragMove();
                Place();
            };
            result.Children.Add(dragHandle);
            var head = new Grid { Margin = new Thickness(12, 0, 10, 0), Background = Brushes.Transparent };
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
            latest = Ui.Button("回到最新回答", (s, e) =>
            {
                scroll.ScrollToEnd();
                question.Focus();
            });
            latest.Content = Ui.IconLabel("latest", "最新");
            latest.SetResourceReference(StyleProperty, "MessageAction");
            latest.ToolTip = "回到最新回答";
            latest.HorizontalAlignment = HorizontalAlignment.Right;
            latest.VerticalAlignment = VerticalAlignment.Center;
            latest.Margin = new Thickness(0, 0, 6, 0);
            latest.Visibility = Visibility.Collapsed;
            Grid.SetColumn(latest, 1);
            head.Children.Add(latest);
            sizeHint.Visibility = Visibility.Collapsed;
            sizeHint.HorizontalAlignment = HorizontalAlignment.Center;
            sizeHint.VerticalAlignment = VerticalAlignment.Center;
            sizeHint.TextAlignment = TextAlignment.Center;
            sizeHint.IsHitTestVisible = false;
            AutomationProperties.SetLiveSetting(sizeHint, AutomationLiveSetting.Polite);
            Grid.SetColumn(sizeHint, 1);
            head.Children.Add(sizeHint);
            sizeHintTimer.Tick += (s, e) =>
            {
                HideReadingHint();
            };
            scroll.ScrollChanged += (s, e) =>
            {
                if (e.OriginalSource == scroll) UpdateLatest();
            };
            originalToggle = Ui.Button("展开原文", (s, e) => ToggleOriginal());
            originalToggle.FontSize = 13;
            originalToggle.MinHeight = originalToggle.Height = 28;
            originalToggle.Padding = new Thickness(8, 0, 6, 0);
            originalToggle.Margin = new Thickness(0, 0, 5, 0);
            var originalLabel = new StackPanel { Orientation = Orientation.Horizontal };
            originalLabel.Children.Add(new TextBlock { Text = "原文", VerticalAlignment = VerticalAlignment.Center });
            var caret = Ui.Icon("down", 15);
            caret.Margin = new Thickness(3, 0, 0, 0);
            caret.RenderTransform = originalArrow;
            caret.RenderTransformOrigin = new Point(0.5, 0.5);
            originalLabel.Children.Add(caret);
            originalToggle.Content = originalLabel;
            AutomationProperties.SetAcceleratorKey(originalToggle, "Alt+O");
            pin = Ui.CloseButton("置顶卡片", (s, e) => SetPinned(!IsPinned));
            var close = Ui.CloseButton("关闭卡片", (s, e) => Dismiss());
            close.Margin = new Thickness(4, 0, 0, 0);
            var windowActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            windowActions.Children.Add(originalToggle);
            windowActions.Children.Add(pin);
            windowActions.Children.Add(close);
            Grid.SetColumn(windowActions, 2);
            head.Children.Add(windowActions);
            head.MouseLeftButtonDown += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed && !windowActions.IsMouseOver && !segments.IsMouseOver && !latest.IsMouseOver)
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
            var direction = Ui.Icon("right", 17);
            direction.HorizontalAlignment = HorizontalAlignment.Center;
            direction.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(direction, 1);
            languageRow.Children.Add(direction);
            foreach (TranslationTarget value in Enum.GetValues(typeof(TranslationTarget))) language.Items.Add(new LanguageItem { Target = value });
            language.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "PopupLanguageItem");
            AutomationProperties.SetName(language, "翻译目标语言");
            Ui.ScrollPastComboBox(language, scroll);
            SetTranslationTarget(target);
            language.PreviewKeyDown += (s, e) =>
            {
                if (language.IsDropDownOpen || Keyboard.Modifiers != ModifierKeys.None) return;
                switch (e.Key)
                {
                    case Key.Up: case Key.Down: case Key.Left: case Key.Right:
                    case Key.PageUp: case Key.PageDown: case Key.Home: case Key.End:
                        language.IsDropDownOpen = true;
                        e.Handled = true;
                        break;
                }
            };
            language.IsTextSearchEnabled = false;
            language.SelectionChanged += (s, e) => { if (!language.IsDropDownOpen) ApplyLanguageChoice(); };
            language.DropDownClosed += (s, e) => ApplyLanguageChoice();
            Grid.SetColumn(language, 2);
            languageRow.Children.Add(language);
            Grid.SetRow(languageRow, 2);
            result.Children.Add(languageRow);

            ApplyReadingSize(fontSize);
            original.SetResourceReference(ForegroundProperty, "Muted");
            originalScroll.Content = original;
            originalScroll.SetResourceReference(StyleProperty, "ReadingScroll");
            AutomationProperties.SetName(originalScroll, "查看原文");
            var sourceRow = new DockPanel();
            copyOriginal = Ui.Button("复制原文", (s, e) => { if (selection != null) CopyResult(copyOriginal, selection.Text); });
            copyOriginal.SetResourceReference(StyleProperty, "MessageIcon");
            copyOriginal.ToolTip = "复制原文";
            copyOriginal.VerticalAlignment = VerticalAlignment.Top;
            copyOriginal.Margin = new Thickness(4, 0, 0, 0);
            DockPanel.SetDock(copyOriginal, Dock.Right);
            sourceRow.Children.Add(copyOriginal);
            sourceRow.Children.Add(originalScroll);
            originalPanel.Child = sourceRow;
            originalPanel.SetResourceReference(Border.BorderBrushProperty, "FieldHoverLine");
            Grid.SetRow(originalPanel, 3);
            result.Children.Add(originalPanel);
            var text = new StackPanel();
            scroll.SetResourceReference(StyleProperty, "CardScroll");
            translationText.Children.Add(translationLoading);
            translationText.Children.Add(answer);
            error.Margin = new Thickness(0, 0, 0, 6);
            error.LineHeight = 20;
            AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
            translationFooter.Children.Add(error);
            text.Children.Add(translationText);
            text.Children.Add(conversation);
            scroll.Content = text;
            Grid.SetRow(scroll, 4);
            result.Children.Add(scroll);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            copy = Ui.Button("复制", OnCopy);
            copy.ToolTip = "复制译文";
            ResetCopy(copy);
            copy.SetResourceReference(StyleProperty, "MessageIcon");
            actions.Children.Add(copy);
            regenerate = Ui.Button("重新生成翻译", (s, e) => { if (!generating) RetryRequested?.Invoke(); });
            regenerate.ToolTip = "重新生成翻译";
            regenerate.Content = Ui.Icon("regenerate", 17);
            regenerate.SetResourceReference(StyleProperty, "MessageIcon");
            regenerate.Margin = new Thickness(4, 0, 0, 0);
            actions.Children.Add(regenerate);
            stopTranslation = Ui.Button("停止翻译", (s, e) => { if (generating) StopRequested?.Invoke(); });
            stopTranslation.Content = Ui.Icon("stop", 17);
            stopTranslation.SetResourceReference(StyleProperty, "MessageIcon");
            stopTranslation.ToolTip = "停止翻译";
            actions.Children.Add(stopTranslation);
            recovery = RecoveryButton();
            actions.Children.Add(recovery);
            translationStreaming.Margin = new Thickness(4, 0, 0, 0);
            actions.Children.Add(translationStreaming);
            translationFooter.Children.Add(actions);
            Grid.SetRow(translationFooter, 5);
            result.Children.Add(translationFooter);
            composer.ColumnDefinitions.Add(new ColumnDefinition());
            composer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            composer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            composer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AutomationProperties.SetName(question, "继续追问");
            AutomationProperties.SetHelpText(question, "Enter 发送，Shift+Enter 换行");
            question.ToolTip = "继续追问，Enter 发送，Shift+Enter 换行";
            question.TextChanged += (s, e) =>
            {
                var previous = composerError.Visibility;
                questionTooLong = question.Text.Length > SelectionSession.QuestionLimit &&
                    SelectionSession.CodePointCount(question.Text.Trim()) > SelectionSession.QuestionLimit;
                if (questionTooLong) composerError.Text = SelectionSession.QuestionLimitMessage;
                composerError.Visibility = questionTooLong ? Visibility.Visible : Visibility.Collapsed;
                UpdateSend();
                if (previous != composerError.Visibility && currentAction == TextAction.Explain) Place();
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
            question.SetValue(TextBlock.LineHeightProperty, 21.0);
            composer.Children.Add(Ui.HintBox(question, "继续追问…", true));
            // A mouse-down on Stop must never turn into a Send on mouse-up.
            send = Ui.Button("发送", (s, e) => SubmitQuestion());
            send.ToolTip = "发送追问 (Enter)";
            stopAnswer = Ui.Button("停止", (s, e) => { if (generating) StopRequested?.Invoke(); });
            stopAnswer.ToolTip = "停止回答";
            foreach (var button in new[] { send, stopAnswer })
            {
                button.SetResourceReference(StyleProperty, "PrimaryButton");
                button.Width = button.Height = button.MinWidth = button.MinHeight = 38;
                button.Padding = new Thickness(0);
                button.Margin = new Thickness(8, 0, 0, 0);
                button.VerticalAlignment = VerticalAlignment.Bottom;
                button.Content = Ui.Icon(button == send ? "send" : "stop", 18);
                Grid.SetColumn(button, 1);
                composer.Children.Add(button);
            }
            composerError.Margin = new Thickness(0, 6, 0, 0);
            AutomationProperties.SetLiveSetting(composerError, AutomationLiveSetting.Polite);
            composerError.Visibility = Visibility.Collapsed;
            Grid.SetRow(composerError, 1);
            Grid.SetColumnSpan(composerError, 2);
            composer.Children.Add(composerError);
            Grid.SetRow(composer, 5);
            result.Children.Add(composer);
            SourceInitialized += (s, e) =>
            {
                NativeMethods.StyleWindow(this, false);
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(WindowMessage);
            };
            SizeChanged += (s, e) => { if (IsVisible && !moving) Place(); };
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(Place));
            PreviewMouseWheel += (s, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control || language.IsDropDownOpen) return;
                e.Handled = true;
                zoomDelta += e.Delta;
                int ticks = zoomDelta / Mouse.MouseWheelDeltaForOneLine;
                zoomDelta %= Mouse.MouseWheelDeltaForOneLine;
                if (ticks != 0) SetReadingSize(readingSize + ticks);
            };
            PreviewKeyDown += (s, e) =>
            {
                var modifiers = Keyboard.Modifiers;
                if (!language.IsDropDownOpen && (modifiers == ModifierKeys.Control ||
                    (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.OemPlus)))
                {
                    switch (e.Key)
                    {
                        case Key.Add: case Key.OemPlus: SetReadingSize(readingSize + 1); break;
                        case Key.Subtract: case Key.OemMinus: SetReadingSize(readingSize - 1); break;
                        case Key.D0: case Key.NumPad0: SetReadingSize(ConnectionConfiguration.DefaultReadingSize); break;
                        default: return;
                    }
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.System && e.SystemKey == Key.O && Keyboard.Modifiers == ModifierKeys.Alt && originalToggle.IsVisible)
                {
                    e.Handled = true;
                    if (!e.IsRepeat) ToggleOriginal();
                    return;
                }
                if (e.Key != Key.Escape) return;
                if (language.IsDropDownOpen) CancelLanguageChoice();
                else if (confirmingRegeneration.HasValue) { HideRegenerationConfirmation(); Place(); }
                else if (originalPanel.IsVisible) ToggleOriginal();
                else Dismiss();
                e.Handled = true;
            };
            Deactivated += (s, e) =>
            {
                var leaving = selection;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (leaving == selection && IsVisible && !IsActive && !NativeMethods.IsOurWindow(NativeMethods.GetForegroundWindow()))
                        DismissIfUnpinned();
                }));
            };
            Closed += (s, e) =>
            {
                CompositionTarget.Rendering -= NotifyPresentation;
                sizeHintTimer.Stop();
                readingMenu.IsOpen = false;
                selection = null;
                IsPinned = false;
            };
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
            translationText.Visibility = translationFooter.Visibility = explain ? Visibility.Collapsed : Visibility.Visible;
            conversation.Visibility = composer.Visibility = explain ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < tabs.Length; i++)
            {
                bool selected = (int)action == i;
                tabs[i].FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                tabs[i].SetResourceReference(BackgroundProperty, selected ? "Selection" : "TransparentBrush");
                tabs[i].SetResourceReference(BorderBrushProperty, selected ? "SelectionLine" : "TransparentBrush");
                tabs[i].SetResourceReference(ForegroundProperty, selected ? "SelectionInk" : "Muted");
                AutomationProperties.SetItemStatus(tabs[i], selected ? "当前动作" : "");
            }
        }
        private void Request(TextAction action)
        {
            Activate();
            tabs[(int)action].Focus();
            var handler = ActionRequested;
            if (handler != null) handler(action);
        }
        private void UpdateLatest()
        {
            bool away = scroll.ScrollableHeight - scroll.VerticalOffset > 24;
            bool showLatest = currentAction == TextAction.Explain && conversationExpanded && away && Width >= 340;
            latest.Visibility = showLatest ? Visibility.Visible : Visibility.Collapsed;
            if (showLatest && Width < 410) HideReadingHint();
            sizeHint.HorizontalAlignment = showLatest ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            sizeHint.Margin = showLatest ? new Thickness(9, 0, 0, 0) : new Thickness();
        }
        private void ApplyReadingSize(int value)
        {
            readingSize = Math.Max(ConnectionConfiguration.MinReadingSize, Math.Min(value, ConnectionConfiguration.MaxReadingSize));
            readingLine = Math.Round(readingSize * 1.56);
            Resources["ReadingSize"] = (double)readingSize;
            Resources["ReadingLine"] = readingLine;
            original.FontSize = readingSize - 1;
            original.SetValue(TextBlock.LineHeightProperty, readingLine - 1);
        }
        private double ReadProgress()
        {
            if (scroll.ScrollableHeight > 0) return scroll.VerticalOffset / scroll.ScrollableHeight;
            return conversationExpanded && currentAction == TextAction.Explain ? 1 : 0;
        }
        internal void SetReadingSize(int value)
        {
            value = Math.Max(ConnectionConfiguration.MinReadingSize, Math.Min(value, ConnectionConfiguration.MaxReadingSize));
            if (value != readingSize)
            {
                double offset = ReadProgress();
                double sourceOffset = originalScroll.ScrollableHeight > 0 ? originalScroll.VerticalOffset / originalScroll.ScrollableHeight : 0;
                ApplyReadingSize(value);
                Place();
                scroll.ScrollToVerticalOffset(scroll.ScrollableHeight * offset);
                originalScroll.ScrollToVerticalOffset(originalScroll.ScrollableHeight * sourceOffset);
                ReadingSizeChanged?.Invoke(value);
            }
            ShowReadingHint("字号 " + readingSize);
        }
        internal void ShowReadingHint(string message)
        {
            sizeHintTimer.Stop();
            sizeHint.Text = message;
            sizeHint.Visibility = Visibility.Visible;
            sizeHintTimer.Start();
            UpdateLatest();
        }
        private void HideReadingHint()
        {
            sizeHintTimer.Stop();
            sizeHint.Visibility = Visibility.Collapsed;
        }
        private void OnCopy(object sender, RoutedEventArgs args)
        {
            if (copyText.Length == 0) return;
            CopyResult(copy, copyText);
        }
        private void ToggleOriginal()
        {
            if (selection == null || selection.TooLong) return;
            bool expand = originalPanel.Visibility != Visibility.Visible;
            if (expand && original.Text.Length == 0)
            {
                original.Text = selection.Text;
                originalScroll.ScrollToTop();
            }
            if (!expand && originalPanel.IsKeyboardFocusWithin) originalToggle.Focus();
            SetOriginalExpanded(expand);
            Place();
        }
        private void SetOriginalExpanded(bool expanded)
        {
            originalPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            originalArrow.Angle = expanded ? 180 : 0;
            string label = expanded ? "收起原文" : "展开原文";
            Ui.LabelIcon(originalToggle, label, label + " (Alt+O)");
            originalToggle.SetResourceReference(BackgroundProperty, expanded ? "Secondary" : "TransparentBrush");
            originalToggle.SetResourceReference(ForegroundProperty, expanded ? "Ink" : "Muted");
        }
        private void Reset()
        {
            readingMenu.IsOpen = false;
            SetPinned(false);
            original.Text = "";
            HideReadingHint();
            zoomDelta = 0;
            SetOriginalExpanded(false);
            ResetCopy(copyOriginal);
            latest.Visibility = Visibility.Collapsed;
            CancelLanguageChoice();
            readingPositions.Clear();
            displayedPage = null;
            userMoved = moving = generating = canAsk = conversationExpanded = false;
            confirmingRegeneration = null;
            MinWidth = MinHeight = 0;
            MaxWidth = MaxHeight = double.PositiveInfinity;
            ResizeMode = ResizeMode.NoResize;
            System.Windows.Shell.WindowChrome.GetWindowChrome(this).ResizeBorderThickness = new Thickness(0);
            conversation.Children.Clear();
            replies.Clear();
            question.IsUndoEnabled = false;
            question.Clear();
            question.IsUndoEnabled = true;
            composerError.Visibility = Visibility.Collapsed;
            answer.Text = error.Text = copyText = "";
            ResetCopy(copy);
            Width = 320;
            Height = 176;
        }
        internal void ShowSelection(SelectionSnapshot snapshot, TextAction action = TextAction.Translate)
        {
            if (IsPinned) return;
            selection = snapshot;
            Reset();
            originalToggle.Visibility = snapshot.TooLong || string.IsNullOrEmpty(snapshot.Text) ? Visibility.Collapsed : Visibility.Visible;
            SetActionView(action);
            new WindowInteropHelper(this).EnsureHandle();
            NativeMethods.StyleWindow(this, false);
            // Move the hidden HWND first so WPF uses the target monitor's DPI when shown.
            NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), (int)snapshot.Release.X, (int)snapshot.Release.Y, 0, 0, 0x11);
            CompositionTarget.Rendering -= NotifyPresentation;
            CompositionTarget.Rendering += NotifyPresentation;
            Show();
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
            var page = Tuple.Create(state.Action, state.Action == TextAction.Translate ? state.Target : TranslationTarget.Automatic);
            bool switching = !page.Equals(displayedPage);
            double progress = 0;
            if (switching)
            {
                HideReadingHint();
                sizeHint.HorizontalAlignment = HorizontalAlignment.Center;
                sizeHint.Margin = new Thickness();
                if (displayedPage != null) readingPositions[displayedPage] = ReadProgress();
                displayedPage = page;
                readingPositions.TryGetValue(page, out progress);
                if (currentAction != state.Action) SetActionView(state.Action);
                if (state.Action == TextAction.Translate)
                {
                    answer.Select(0, 0);
                    SetTranslationTarget(state.Target);
                }
            }
            bool bottom = scroll.ScrollableHeight - scroll.VerticalOffset < 24;
            bool wasGenerating = generating;
            generating = state.Status == AnswerStatus.Waiting || state.Status == AnswerStatus.Streaming;
            if (state.Action == TextAction.Explain)
            {
                var turns = state.Explanation ?? new List<ExplanationTurn> { new ExplanationTurn { Text = state.Text, Error = state.Error, Status = state.Status, OpenSettings = state.OpenSettings } };
                // Regenerating an earlier answer and asking a new question can
                // produce the same number of rows between two render ticks.
                int shared = 0;
                while (shared < replies.Count && shared < turns.Count && replies[shared].Question == turns[shared].Question) shared++;
                bool newTurn = shared != replies.Count || shared != turns.Count;
                if (shared < replies.Count)
                {
                    HideRegenerationConfirmation();
                    conversation.Children.RemoveRange(shared, replies.Count - shared);
                    replies.RemoveRange(shared, replies.Count - shared);
                }
                while (replies.Count < turns.Count) AddReply(turns[replies.Count], replies.Count);
                if (generating || newTurn) HideRegenerationConfirmation();
                conversationExpanded = turns.Count > 1;
                int first = newTurn || switching || generating != wasGenerating ? 0 : Math.Max(0, turns.Count - 1);
                for (int i = first; i < turns.Count; i++)
                {
                    UpdateReply(replies[i], turns[i], !generating, state.RecoveryLabel);
                }
                canAsk = state.Status == AnswerStatus.Complete;
                UpdateSend();
                Place();
                if (switching) scroll.ScrollToVerticalOffset(scroll.ScrollableHeight * progress);
                else if (newTurn || (turns.Count > 1 && bottom && replies[turns.Count - 1].Body.SelectionLength == 0)) scroll.ScrollToEnd();
                UpdateLatest();
                return;
            }
            latest.Visibility = Visibility.Collapsed;
            bool waiting = state.Text.Length == 0 && state.Status == AnswerStatus.Waiting;
            translationLoading.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
            translationStreaming.Visibility = state.Status == AnswerStatus.Streaming ? Visibility.Visible : Visibility.Collapsed;
            UpdateText(answer, state.Text);
            error.Text = state.Error ?? languageWarning ?? "";
            error.Visibility = error.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            error.SetResourceReference(ForegroundProperty, state.OpenSettings || state.RecoveryLabel != null ? "Muted" : "Ink");
            UpdateRecovery(recovery, state.Status, state.OpenSettings, state.RecoveryLabel);
            if (copyText != state.Text) { copyText = state.Text; ResetCopy(copy); }
            copy.IsEnabled = copyText.Length > 0;
            copy.Visibility = copyText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            regenerate.Visibility = state.Status == AnswerStatus.Complete ? Visibility.Visible : Visibility.Collapsed;
            stopTranslation.Visibility = generating ? Visibility.Visible : Visibility.Collapsed;
            stopTranslation.Margin = new Thickness(copyText.Length == 0 ? 0 : 4, 0, 0, 0);
            Place();
            if (waiting) scroll.ScrollToTop();
            else if (switching) scroll.ScrollToVerticalOffset(scroll.ScrollableHeight * progress);
        }

        private void ConfigureReadingMenu()
        {
            readingMenu.SetResourceReference(StyleProperty, "ReadingMenu");
            MenuItem AddItem(string title, string shortcut, Action<TextBox> action)
            {
                var item = new MenuItem { Header = title, InputGestureText = shortcut };
                item.Click += (s, e) =>
                {
                    var source = readingMenu.PlacementTarget as TextBox;
                    if (source != null && source.IsVisible) action(source);
                };
                readingMenu.Items.Add(item);
                return item;
            }
            var selectedText = AddItem("复制所选文字", "Ctrl+C", source => CopyReadingText(source.SelectedText));
            AddItem("复制全部", "", source => CopyReadingText(source.Text));
            AddItem("全选", "Ctrl+A", source => { source.Focus(); source.SelectAll(); });
            var divider = new Separator();
            divider.SetResourceReference(TemplateProperty, "MenuDivider");
            readingMenu.Items.Add(divider);
            var larger = AddItem("放大字号", "Ctrl++", source => SetReadingSize(readingSize + 1));
            var smaller = AddItem("缩小字号", "Ctrl+-", source => SetReadingSize(readingSize - 1));
            var reset = AddItem("恢复默认字号", "Ctrl+0", source => SetReadingSize(ConnectionConfiguration.DefaultReadingSize));
            readingMenu.Opened += (s, e) =>
            {
                var source = readingMenu.PlacementTarget as TextBox;
                selectedText.IsEnabled = source != null && source.SelectionLength > 0;
                larger.IsEnabled = readingSize < ConnectionConfiguration.MaxReadingSize;
                smaller.IsEnabled = readingSize > ConnectionConfiguration.MinReadingSize;
                reset.IsEnabled = readingSize != ConnectionConfiguration.DefaultReadingSize;
            };
            original.ContextMenu = answer.ContextMenu = readingMenu;
        }
        private void CopyReadingText(string text)
        {
            if (text.Length == 0) return;
            try { Ui.CopyText(text); ShowReadingHint("已复制"); }
            catch (ExternalException) { ShowReadingHint("复制失败"); }
        }
        private static TextBox ReadingText(string name)
        {
            var text = new TextBox();
            text.SetResourceReference(StyleProperty, "ReadingText");
            AutomationProperties.SetName(text, name);
            AutomationProperties.SetHelpText(text, "Ctrl 加滚轮调整字号，Ctrl+0 恢复默认字号。");
            return text;
        }

        private static void UpdateText(TextBox body, string value)
        {
            body.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            string previous = body.Text;
            if (previous == value) return;
            // Keep a selection intact when more of the same reply arrives.
            if (previous.Length > 0 && value.StartsWith(previous, StringComparison.Ordinal))
                body.AppendText(value.Substring(previous.Length));
            else body.Text = value;
        }

        private void AddReply(ExplanationTurn turn, int index)
        {
            var row = new StackPanel { Margin = new Thickness(0, index > 0 ? 9 : 0, 0, 2) };
            if (turn.Question != null)
            {
                var prompt = ReadingText("第 " + index + " 次追问");
                prompt.ContextMenu = readingMenu;
                prompt.Text = turn.Question;
                var bubble = new Border { Child = prompt, CornerRadius = new CornerRadius(11, 11, 3, 11), Padding = new Thickness(11, 6, 11, 6),
                    BorderThickness = new Thickness(1), Margin = new Thickness(34, 0, 0, 12), HorizontalAlignment = HorizontalAlignment.Right };
                bubble.SetResourceReference(Border.BackgroundProperty, "Bubble");
                bubble.SetResourceReference(Border.BorderBrushProperty, "SelectionLine");
                row.Children.Add(bubble);
            }
            var body = ReadingText("第 " + (index + 1) + " 条回答");
            body.ContextMenu = readingMenu;
            var waiting = Ui.Loading(index == 0 ? "正在解释…" : "正在回答…");
            row.Children.Add(waiting);
            row.Children.Add(body);
            var failure = Ui.Text("", 13, "Muted");
            failure.LineHeight = 20;
            AutomationProperties.SetLiveSetting(failure, AutomationLiveSetting.Polite);
            failure.Margin = new Thickness(0, 6, 0, 0);
            row.Children.Add(failure);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var copyReply = Ui.Button("复制第 " + (index + 1) + " 条回答", (s, e) =>
            {
                var button = (Button)s;
                CopyResult(button, (string)button.Tag);
            });
            ResetCopy(copyReply);
            copyReply.ToolTip = "复制回答";
            copyReply.SetResourceReference(StyleProperty, "MessageIcon");
            actions.Children.Add(copyReply);
            var regenerateReply = Ui.Button("重新生成第 " + (index + 1) + " 条回答", (s, e) => RequestRegeneration(index));
            regenerateReply.Content = Ui.Icon("regenerate", 16);
            regenerateReply.ToolTip = "重新生成回答";
            regenerateReply.SetResourceReference(StyleProperty, "MessageIcon");
            regenerateReply.Margin = new Thickness(4, 0, 0, 0);
            actions.Children.Add(regenerateReply);
            var retry = RecoveryButton();
            actions.Children.Add(retry);
            var streaming = new LoadingIndicator { Margin = new Thickness(4, 0, 0, 0) };
            actions.Children.Add(streaming);
            row.Children.Add(actions);
            var choices = new StackPanel { Orientation = Orientation.Horizontal };
            var confirmationText = Ui.Text("", 13);
            confirmationText.Margin = new Thickness(0, 0, 8, 0);
            confirmationText.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetLiveSetting(confirmationText, AutomationLiveSetting.Polite);
            var confirm = Ui.Button("确认重新生成第 " + (index + 1) + " 条回答", (s, e) => RegenerateReply(index));
            confirm.Content = "重新生成";
            confirm.SetResourceReference(StyleProperty, "MessageAction");
            confirm.Margin = new Thickness(6, 0, 0, 0);
            var cancel = Ui.Button("取消重新生成", (s, e) => { HideRegenerationConfirmation(); Place(); });
            cancel.Content = "取消";
            cancel.SetResourceReference(StyleProperty, "MessageAction");
            cancel.SetResourceReference(BackgroundProperty, "TransparentBrush");
            choices.Children.Add(cancel);
            choices.Children.Add(confirm);
            var options = new DockPanel();
            DockPanel.SetDock(choices, Dock.Right);
            options.Children.Add(choices);
            options.Children.Add(confirmationText);
            var confirmation = new Border { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0),
                Child = options, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7, 7, 7), BorderThickness = new Thickness(1) };
            confirmation.SetResourceReference(Border.BackgroundProperty, "Secondary");
            confirmation.SetResourceReference(Border.BorderBrushProperty, "Line");
            row.Children.Add(confirmation);
            conversation.Children.Add(row);
            replies.Add(new ReplyView { Body = body, Question = turn.Question, Error = failure, Waiting = waiting, Streaming = streaming, Copy = copyReply, Recovery = retry,
                Regenerate = regenerateReply, Confirmation = confirmation, ConfirmationText = confirmationText, Cancel = cancel });
        }

        private static void UpdateReply(ReplyView view, ExplanationTurn turn, bool idle, string recoveryLabel)
        {
            bool waiting = turn.Text.Length == 0 && turn.Status == AnswerStatus.Waiting;
            view.Waiting.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
            view.Streaming.Visibility = turn.Status == AnswerStatus.Streaming ? Visibility.Visible : Visibility.Collapsed;
            UpdateText(view.Body, turn.Text);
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
            UpdateRecovery(view.Recovery, turn.Status, turn.OpenSettings, recoveryLabel);
        }

        private Button RecoveryButton()
        {
            var button = Ui.Button("重试", (s, e) =>
            {
                if (Equals(((Button)s).Tag, true)) SettingsRequested?.Invoke();
                else RetryRequested?.Invoke();
            });
            button.SetResourceReference(StyleProperty, "MessageAction");
            return button;
        }
        private static void UpdateRecovery(Button button, AnswerStatus status, bool settings, string label)
        {
            label = label ?? (settings ? "打开设置" : "重试");
            button.Visibility = status == AnswerStatus.Error && label.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (button.Visibility == Visibility.Visible)
                button.Content = Ui.IconLabel(settings ? "connection" : label == "重试" ? "regenerate" : "right", label, 15);
            button.Tag = settings;
            AutomationProperties.SetName(button, label);
        }

        private static void ResetCopy(Button button)
        {
            if (!(button.Content is string) && string.IsNullOrEmpty(AutomationProperties.GetItemStatus(button))) return;
            button.Content = Ui.Icon("copy", 16);
            AutomationProperties.SetItemStatus(button, "");
        }

        private static void CopyResult(Button button, string text)
        {
            try
            {
                Ui.CopyText(text);
                var icon = Ui.Icon("check", 17);
                icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Success");
                button.Content = icon;
                AutomationProperties.SetItemStatus(button, "已复制");
            }
            catch (ExternalException)
            {
                var icon = Ui.Icon("warning", 16);
                icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Error");
                button.Content = icon;
                AutomationProperties.SetItemStatus(button, "复制失败，请重试");
            }
            var feedback = button.Content;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (button.Content == feedback) ResetCopy(button);
            };
            timer.Start();
        }

        private void RequestRegeneration(int index)
        {
            if (generating) return;
            HideRegenerationConfirmation();
            int following = replies.Count - index - 1;
            if (following == 0) { RegenerateReply(index); return; }
            confirmingRegeneration = index;
            replies[index].ConfirmationText.Text = "将清除后续 " + following + " 轮问答。";
            replies[index].Confirmation.Visibility = Visibility.Visible;
            replies[index].Cancel.Focus();
            Place();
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
            if (!confirmingRegeneration.HasValue) return;
            int index = confirmingRegeneration.Value;
            confirmingRegeneration = null;
            if (index >= replies.Count) return;
            var reply = replies[index];
            bool restoreFocus = reply.Confirmation.IsKeyboardFocusWithin;
            reply.Confirmation.Visibility = Visibility.Collapsed;
            if (restoreFocus) reply.Regenerate.Focus();
        }

        private void SubmitQuestion()
        {
            if (!canAsk || questionTooLong || string.IsNullOrWhiteSpace(question.Text)) return;
            var handler = QuestionSubmitted;
            if (handler != null) handler(question.Text);
        }

        private void UpdateSend()
        {
            if (send == null) return;
            stopAnswer.Visibility = generating ? Visibility.Visible : Visibility.Collapsed;
            send.Visibility = generating ? Visibility.Collapsed : Visibility.Visible;
            send.IsEnabled = canAsk && !questionTooLong && !string.IsNullOrWhiteSpace(question.Text);
        }

        internal void ClearQuestion() { question.Clear(); composerError.Visibility = Visibility.Collapsed; question.Focus(); Place(); }
        internal void ShowComposerError(string message) { composerError.Text = message; composerError.Visibility = Visibility.Visible; Place(); }
        internal void ShowConfigurationNeeded(TextAction action, bool saved = false, TranslationTarget target = TranslationTarget.Automatic)
        {
            Render(new Answer { Action = action, Target = target, Status = AnswerStatus.Error, OpenSettings = !saved,
                Error = saved ? "连接已更新，确认后将使用当前模型处理选区。" : "请先设置并选择一个可用的模型连接。",
                RecoveryLabel = saved ? (action == TextAction.Explain ? "开始解释" : "开始翻译") : null });
        }
        private void Place()
        {
            if (selection == null || positioning || moving) return;
            positioning = true;
            try
            {
                // WPF can still have the previous answer's DesiredSize until
                // pending child layout changes have reached the card.
                UpdateLayout();
                NativeMethods.Rect currentBounds;
                NativeMethods.GetWindowRect(new WindowInteropHelper(this).Handle, out currentBounds);
                bool manual = IsPinned || userMoved;
                Point position = new Point(currentBounds.Left, currentBounds.Top);
                var monitor = manual ? currentBounds.Center : selection.Release;
                double scale = NativeMethods.MonitorScale(monitor);
                Rect work = NativeMethods.WorkArea(monitor);
                bool dialog = currentAction == TextAction.Explain && conversationExpanded;
                double preferredWidth = currentAction == TextAction.Explain ? 420 : 320;
                double width = Math.Min(preferredWidth, work.Width / scale);
                MinWidth = Math.Min(300, work.Width / scale);
                MinHeight = Math.Min(176, work.Height / scale);
                MaxWidth = work.Width / scale;
                MaxHeight = work.Height / scale;
                Width = width;
                FrameworkElement footer = currentAction == TextAction.Explain ? (FrameworkElement)composer : translationFooter;
                footer.Measure(new Size(Math.Max(0, width - 2), double.PositiveInfinity));
                double chromeHeight = 48 + (languageRow.Visibility == Visibility.Visible ? 40 : 0) + footer.DesiredSize.Height;
                if (originalPanel.Visibility == Visibility.Visible)
                {
                    originalScroll.MaxHeight = Math.Max(30, Math.Min(88, MaxHeight - chromeHeight - 100));
                    originalPanel.Measure(new Size(Math.Max(0, width - 2), double.PositiveInfinity));
                    chromeHeight += originalPanel.DesiredSize.Height;
                }
                // A selection spanning the work area can leave no vertical gap.
                // In that case Placement uses the side or overlaps the selection.
                double readableHeight = Math.Max(MinHeight, chromeHeight + scroll.Padding.Top + scroll.Padding.Bottom + 2 * readingLine);
                bool above = false;
                double maxHeight = manual ? MaxHeight : Placement.HeightBudget(selection, work, scale, readableHeight, out above);
                double autoHeight = currentAction == TextAction.Explain ? Math.Min(320 + originalPanel.DesiredSize.Height, maxHeight) : maxHeight;
                readingRow.Height = dialog ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
                // Give long translations a whole number of text lines at the top.
                double scrollLimit = Math.Min(340, autoHeight - chromeHeight);
                if (currentAction == TextAction.Translate)
                {
                    double padding = scroll.Padding.Top + scroll.Padding.Bottom;
                    scrollLimit = Math.Floor((scrollLimit - padding) / readingLine) * readingLine + padding;
                }
                scroll.MaxHeight = dialog ? double.PositiveInfinity : Math.Max(28, scrollLimit);
                var content = (FrameworkElement)Content;
                content.Measure(new Size(width, dialog ? maxHeight : autoHeight));
                Height = Math.Max(MinHeight, dialog ? Math.Min(380 + originalPanel.DesiredSize.Height, maxHeight) : Math.Min(autoHeight, content.DesiredSize.Height));
                UpdateLayout();
                var rect = manual
                    ? new Rect(Math.Max(work.Left, Math.Min(position.X, work.Right - width * scale)), Math.Max(work.Top, Math.Min(position.Y, work.Bottom - Height * scale)), width * scale, Height * scale)
                    : Placement.Calculate(selection.Anchor, selection.Release, work, new Size(width, Height), scale, selection.Exclusion, above);
                int x = (int)Math.Round(rect.X), y = (int)Math.Round(rect.Y);
                int w = (int)Math.Ceiling(rect.Width), h = (int)Math.Ceiling(rect.Height);
                if (currentBounds.Left != x || currentBounds.Top != y || currentBounds.Right != x + w || currentBounds.Bottom != y + h)
                    NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, w, h, 0x14);
            }
            finally { positioning = false; }
        }
        private void ApplyLanguageChoice()
        {
            if (loadingLanguage || language.SelectedItem == null || !IsVisible || selection == null || currentAction != TextAction.Translate) return;
            var choice = ((LanguageItem)language.SelectedItem).Target;
            if (TargetLanguage == choice) return;
            TargetLanguage = choice;
            languageWarning = null;
            TranslationTargetRequested?.Invoke(choice);
        }
        private void CancelLanguageChoice()
        {
            if (!language.IsDropDownOpen) return;
            SetTranslationTarget(TargetLanguage);
            language.IsDropDownOpen = false;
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
            Ui.LabelIcon(pin, value ? "取消置顶" : "置顶卡片");
            AutomationProperties.SetItemStatus(pin, value ? "已置顶" : "未置顶");
            pin.SetResourceReference(BackgroundProperty, value ? "Selection" : "TransparentBrush");
            var icon = Ui.Icon("pin", 18);
            pin.SetResourceReference(ForegroundProperty, value ? "SelectionInk" : "Muted");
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
            if (selection == null) return;
            CompositionTarget.Rendering -= NotifyPresentation;
            Hide();
            selection = null;
            Reset();
            var handler = Dismissed;
            if (handler != null) handler();
        }
    }
}
