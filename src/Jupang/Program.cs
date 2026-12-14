using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Jupang
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 4 && args[0] == "--resident-ui")
            {
                Ui.ConfigureRendering();
                var app = new JupangApplication();
                using (var resident = new ResidentUi(args[1], args[2], args[3], app.Dispatcher))
                {
                    app.Resident = resident;
                    NativeMethods.ResidentProcessId = resident.ParentId;
                    app.Run();
                }
                return;
            }
            string executable = Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location), "Jupang.exe");
            if (File.Exists(executable)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = false, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
            else MessageBox.Show("请从完整程序目录中的 Jupang.exe 启动句旁。", "句旁", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    internal sealed class JupangApplication : Application
    {
        private Theme theme;
        private ModelClient client;
        private ConnectionStore connections;
        private PopupWindow popup;
        private SettingsWindow settings;
        private SelectionSnapshot selected, deferredSelection;
        private SelectionSession session;
        private TextAction currentAction;
        private TranslationTarget translationTarget;
        private int renderQueued;
        private readonly DispatcherTimer renderTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
        private readonly DispatcherTimer sizeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(450) };
        private int readingSize;
        private int settingsRequest;
        private bool exiting;
        internal IResidentUi Resident { get; set; }

        internal JupangApplication(ConnectionStore connections = null, ModelClient client = null)
        {
            this.connections = connections;
            this.client = client;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            sizeTimer.Tick += (s, e) => SaveReadingSize();
            renderTimer.Tick += (s, e) =>
            {
                renderTimer.Stop();
                Interlocked.Exchange(ref renderQueued, 0);
                if (!exiting && session != null && selected != null) popup.Render(session.Current);
            };
        }
        protected override void OnStartup(StartupEventArgs args)
        {
            base.OnStartup(args);
            try
            {
                Ui.InstallStyles(Resources);
                theme = new Theme(Resources, Dispatcher);
                if (connections == null)
                {
                    string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jupang", "connections.xml");
                    connections = new ConnectionStore(new XmlConfigurationFile(path), new WindowsCredentialStore());
                }
                theme.SetPreference(connections.Configuration.ThemePreference);
                translationTarget = connections.Configuration.TranslationTarget;
                readingSize = connections.Configuration.ReadingSize;
                Resident.Received += ReceiveResidentCommand;
                Resident.Start();
                if (connections.MigrationWarning != null) MessageBox.Show(connections.MigrationWarning, "句旁", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException || error is InvalidOperationException || error is ArgumentException || error is Win32Exception)
            {
                MessageBox.Show("句旁未能启动。请检查本机连接配置、Windows 凭据管理器及桌面可访问性。现有配置保留在 %LOCALAPPDATA%\\Jupang。", "句旁", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        private void CreatePopup()
        {
            if (popup != null) return;
            popup = new PopupWindow(translationTarget, readingSize);
            popup.ReadingSizeChanged += size =>
            {
                readingSize = size;
                sizeTimer.Stop();
                sizeTimer.Start();
            };
            popup.ActionRequested += action => { currentAction = action; RunAction(false); };
            popup.TranslationTargetRequested += target =>
            {
                translationTarget = target;
                bool saveFailed = false;
                try { connections.SaveTranslationTarget(target); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { saveFailed = true; }
                popup.ShowLanguageSaveWarning(saveFailed);
                currentAction = TextAction.Translate;
                RunAction(false);
            };
            popup.RetryRequested += () => RunAction(true);
            popup.QuestionSubmitted += ContinueExplanation;
            popup.RegenerateRequested += RegenerateExplanation;
            popup.StopRequested += StopGeneration;
            popup.SettingsRequested += OpenModelSettings;
            popup.Dismissed += ClearSelection;
            // Alt+F4 closes the HWND. A closed WPF window cannot be shown again.
            popup.Closed += (s, e) =>
            {
                popup = null;
                ClearSelection();
                PublishResidentState();
            };
            popup.IsVisibleChanged += (s, e) => PublishResidentState();
            popup.PinChanged += PublishResidentState;
            popup.Presented += gesture => Resident.Send(ResidentEvent.Presented, unchecked((int)gesture));
        }
        private void SaveReadingSize()
        {
            sizeTimer.Stop();
            try { connections.SaveReadingSize(readingSize); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                if (!exiting && popup != null && popup.IsVisible) popup.ShowReadingHint("字号未保存");
            }
        }
        private void PublishResidentState()
        {
            if (exiting) return;
            int state = (popup != null && popup.IsVisible ? 1 : 0) | (popup != null && popup.IsPinned ? 2 : 0) | (settings != null && settings.IsVisible ? 4 : 0);
            Resident.Send(ResidentEvent.State, state);
        }
        private void ReceiveResidentCommand(ResidentCommand command, BinaryReader packet)
        {
            switch (command)
            {
                case ResidentCommand.Selection:
                    int action = packet.ReadInt32();
                    if (action < 0 || action > 1) throw new InvalidDataException();
                    var snapshot = ResidentUi.ReadSelection(packet);
                    if (popup != null && popup.IsPinned) break;
                    CreatePopup();
                    ClearSelection(); selected = deferredSelection = snapshot; currentAction = (TextAction)action;
                    popup.ShowSelection(snapshot, (TextAction)action);
                    popup.Render(new Answer { Action = currentAction, Target = translationTarget, Status = AnswerStatus.Waiting });
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                    {
                        if (!exiting && deferredSelection == snapshot) RunAction(false);
                    }));
                    break;
                case ResidentCommand.Settings:
                    bool manage = packet.ReadInt32() != 0;
                    int request = packet.BaseStream.Position < packet.BaseStream.Length ? packet.ReadInt32() : 0;
                    OpenSettings(manage, false, request); break;
                case ResidentCommand.CancelSettings:
                    if (packet.ReadInt32() == settingsRequest && settings != null) settings.Close();
                    break;
                case ResidentCommand.Dismiss: if (popup != null) popup.DismissIfUnpinned(); break;
                case ResidentCommand.Theme:
                    int preference = packet.ReadInt32();
                    if (!Enum.IsDefined(typeof(ThemePreference), preference)) throw new InvalidDataException();
                    ChangeTheme((ThemePreference)preference); break;
                case ResidentCommand.Order:
                    var order = new ToolbarAction[3];
                    for (int i = 0; i < order.Length; i++) order[i] = (ToolbarAction)packet.ReadInt32();
                    if (!ToolbarLayout.IsValid(order)) throw new InvalidDataException();
                    try { connections.SaveToolbarOrder(order); Resident.Send(ResidentEvent.Configuration); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Resident.Send(ResidentEvent.SaveFailed, 1); }
                    break;
                case ResidentCommand.Shutdown: Shutdown(); break;
            }
            PublishResidentState();
        }
        private void OpenModelSettings()
        {
            var config = connections.Configuration;
            OpenSettings(config.Active == null && config.Connections.Count > 0, config.Active != null);
        }
        private void OpenSettings(bool manage, bool editActive = false, int request = 0)
        {
            if (exiting || connections == null) return;
            settingsRequest = request;
            if (settings != null)
            {
                if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
                if (editActive && connections.Configuration.Active != null) settings.EditConnection(connections.Configuration.Active.Id);
                else settings.ShowPage(manage);
                settings.PreparePresentation();
                if (request == 0) settings.Activate();
                return;
            }
            settings = new SettingsWindow(connections, manage);
            var opened = settings;
            // A pinned card must not cover the connection form it opened.
            settings.Activated += (s, e) => { if (popup != null) popup.Topmost = false; };
            settings.Deactivated += (s, e) => { if (popup != null) popup.Topmost = true; };
            settings.Presented += () => { if (settings == opened && settingsRequest != 0) Resident.Send(ResidentEvent.SettingsPresented, settingsRequest); };
            if (editActive && connections.Configuration.Active != null) settings.EditConnection(connections.Configuration.Active.Id);
            settings.ConnectionChanged += affectsActiveConnection =>
            {
                Resident.Send(ResidentEvent.Configuration);
                if (!affectsActiveConnection) return;
                deferredSelection = null;
                if (session != null) { session.Dispose(); session = null; }
                if (selected != null && !selected.TooLong) popup.ShowConfigurationNeeded(currentAction, connections.Configuration.Active != null, translationTarget);
            };
            settings.Closed += (s, e) => { settings = null; Resident.Send(ResidentEvent.Configuration); PublishResidentState(); };
            settings.ShowActivated = request == 0;
            settings.PreparePresentation();
            settings.Show();
            if (request == 0) settings.Activate();
            PublishResidentState();
        }
        private void ChangeTheme(ThemePreference preference)
        {
            try
            {
                connections.SaveThemePreference(preference);
                theme.SetPreference(preference);
                Resident.Send(ResidentEvent.Configuration);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                MessageBox.Show("主题未能保存，当前设置未更改。请检查本机配置目录后重试。", "句旁", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        private async void RunAction(bool retry)
        {
            if (selected == null || exiting) return;
            deferredSelection = null;
            if (selected.TooLong)
            {
                popup.Render(new Answer { Action = currentAction, Target = translationTarget, Status = AnswerStatus.Error,
                    Error = SelectionSession.SelectionLimitMessage, RecoveryLabel = "" });
                return;
            }
            string key;
            Connection connection = connections.Configuration.Active;
            try { key = connections.ReadActiveKey(); }
            catch (Win32Exception) { key = null; }
            if (connection == null || string.IsNullOrWhiteSpace(key))
            {
                popup.ShowConfigurationNeeded(currentAction, false, translationTarget);
                OpenModelSettings();
                return;
            }
            if (session == null)
            {
                if (client == null) client = new ModelClient();
                session = new SelectionSession(selected.Text, client);
                session.Changed += QueueRender;
            }
            await session.RunAsync(currentAction, connection.Clone(), key, retry, translationTarget);
        }
        private void StopGeneration()
        {
            if (deferredSelection != null)
            {
                deferredSelection = null;
                popup.Render(new Answer { Action = currentAction, Target = translationTarget, Status = AnswerStatus.Error,
                    Error = SelectionSession.StoppedMessage(currentAction) });
            }
            else if (session != null) session.Stop();
        }
        private void QueueRender()
        {
            if (Interlocked.Exchange(ref renderQueued, 1) != 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!exiting) renderTimer.Start(); }));
        }
        private async void ContinueExplanation(string question)
        {
            if (session == null || selected == null || currentAction != TextAction.Explain || exiting) return;
            var connection = connections.Configuration.Active;
            string key;
            try { key = connections.ReadActiveKey(); }
            catch (Win32Exception) { key = null; }
            if (connection == null || string.IsNullOrWhiteSpace(key))
            {
                popup.ShowComposerError("请先确认当前模型连接及 Key，再发送追问。");
                OpenModelSettings();
                return;
            }
            try
            {
                Task request = session.AskAsync(question, connection.Clone(), key);
                popup.ClearQuestion();
                await request;
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException) { popup.ShowComposerError(error.Message); }
        }
        private async void RegenerateExplanation(int index)
        {
            if (session == null || selected == null || currentAction != TextAction.Explain || exiting) return;
            var connection = connections.Configuration.Active;
            string key;
            try { key = connections.ReadActiveKey(); }
            catch (Win32Exception) { key = null; }
            if (connection == null || string.IsNullOrWhiteSpace(key))
            {
                popup.ShowComposerError("请先确认当前模型连接及 Key，再重新生成。");
                OpenModelSettings();
                return;
            }
            try { await session.RegenerateExplanationAsync(index, connection.Clone(), key); }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException) { popup.ShowComposerError(error.Message); }
        }
        private void ClearSelection()
        {
            if (session != null) { session.Dispose(); session = null; }
            selected = deferredSelection = null;
        }
        protected override void OnExit(ExitEventArgs args)
        {
            exiting = true;
            if (sizeTimer.IsEnabled) SaveReadingSize();
            renderTimer.Stop();
            ClearSelection();
            if (client != null) client.Dispose();
            if (theme != null) theme.Dispose();
            base.OnExit(args);
        }
    }
}
