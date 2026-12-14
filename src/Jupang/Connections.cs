using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;

namespace Jupang
{
    public enum Provider { DeepSeek, OpenAI, Anthropic, Gemini, Custom }
    public enum ThemePreference { System, Light, Dark }
    public enum ToolbarAction { Translate, Explain, Copy }

    internal enum ConnectionField { Name, Address, Model, Key }

    internal sealed class ConnectionInputException : ArgumentException
    {
        internal ConnectionField Field { get; }
        internal ConnectionInputException(ConnectionField field, string message) : base(message) { Field = field; }
    }

    internal static class ToolbarLayout
    {
        internal static ToolbarAction[] DefaultOrder { get { return new[] { ToolbarAction.Translate, ToolbarAction.Explain, ToolbarAction.Copy }; } }
        internal static bool IsValid(ToolbarAction[] order)
        {
            return order != null && order.Length == 3 && order.Distinct().Count() == 3 && order.All(action => Enum.IsDefined(typeof(ToolbarAction), action));
        }
    }

    public sealed class Connection
    {
        [XmlAttribute] public string Id { get; set; }
        [XmlAttribute] public string Name { get; set; }
        [XmlAttribute] public Provider Provider { get; set; }
        [XmlAttribute] public string BaseAddress { get; set; }
        [XmlAttribute] public string Model { get; set; }

        public Connection Clone() { return (Connection)MemberwiseClone(); }

        public static string DefaultAddress(Provider provider)
        {
            switch (provider)
            {
                case Provider.OpenAI: return "https://api.openai.com/v1";
                case Provider.DeepSeek: return "https://api.deepseek.com/v1";
                case Provider.Anthropic: return "https://api.anthropic.com/v1";
                case Provider.Gemini: return "https://generativelanguage.googleapis.com/v1beta";
                default: return "";
            }
        }

        public static string NormalizeAddress(string address)
        {
            Uri uri;
            if (!Uri.TryCreate((address ?? "").Trim(), UriKind.Absolute, out uri) ||
                uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) ||
                !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment))
                throw new ConnectionInputException(ConnectionField.Address, "请填写 HTTPS 地址，去掉账号、查询参数和片段。");
            return uri.AbsoluteUri.TrimEnd('/');
        }

        public void Validate()
        {
            if (!Enum.IsDefined(typeof(Provider), Provider)) throw new ArgumentException("请选择服务商。");
            BaseAddress = NormalizeAddress(Provider == Provider.Custom ? BaseAddress : DefaultAddress(Provider));
            Model = (Model ?? "").Trim();
            if (Provider == Provider.Gemini && Model.StartsWith("models/", StringComparison.Ordinal))
                Model = Model.Substring("models/".Length).Trim();
            if (Model.Length == 0 || Model.Length > 256 || Model.Any(char.IsControl))
                throw new ConnectionInputException(ConnectionField.Model, "请填写服务商提供的模型 ID，最多 256 个字符。");
        }

        internal void ValidateName()
        {
            Name = (Name ?? "").Trim();
            if (Name.Length == 0 || Name.Length > 80 || Name.Any(char.IsControl))
                throw new ConnectionInputException(ConnectionField.Name, "请填写连接名称，最多 80 个字符。");
        }

        internal static string ProviderLabel(Provider provider)
        {
            switch (provider)
            {
                case Provider.DeepSeek: return "DeepSeek";
                case Provider.OpenAI: return "OpenAI";
                case Provider.Anthropic: return "Anthropic（Claude）";
                case Provider.Gemini: return "Google Gemini";
                default: return "自定义";
            }
        }

        public string CredentialTarget { get { return "Jupang/" + Id + "/" + Provider + "/" + Uri.EscapeDataString(NormalizeAddress(BaseAddress)); } }
    }

    [XmlRoot("JupangConnections")]
    public sealed class ConnectionConfiguration
    {
        internal const int DefaultReadingSize = 14, MinReadingSize = 12, MaxReadingSize = 24;
        private int readingSize = DefaultReadingSize;
        [XmlAttribute] public int Version { get; set; } = 2;
        [XmlAttribute] public string CurrentConnectionId { get; set; }
        [XmlAttribute("CurrentProvider")] public Provider LegacyCurrentProvider { get; set; }
        public bool ShouldSerializeLegacyCurrentProvider() { return false; }
        [XmlAttribute] public TranslationTarget TranslationTarget { get; set; }
        [XmlAttribute] public ThemePreference ThemePreference { get; set; }
        [XmlAttribute, System.ComponentModel.DefaultValue(DefaultReadingSize)]
        public int ReadingSize
        {
            get { return readingSize; }
            set { readingSize = Math.Max(MinReadingSize, Math.Min(value, MaxReadingSize)); }
        }
        [XmlArray("ToolbarOrder"), XmlArrayItem("Action")] public ToolbarAction[] ToolbarOrder { get; set; } = ToolbarLayout.DefaultOrder;
        [XmlElement("Connection")] public List<Connection> Connections { get; set; } = new List<Connection>();
        public Connection Active { get { return Connections.FirstOrDefault(c => c.Id == CurrentConnectionId && !string.IsNullOrEmpty(c.Id)); } }
        public ConnectionConfiguration Clone()
        {
            return new ConnectionConfiguration { Version = Version, CurrentConnectionId = CurrentConnectionId,
                LegacyCurrentProvider = LegacyCurrentProvider, TranslationTarget = TranslationTarget, ThemePreference = ThemePreference,
                ReadingSize = ReadingSize, ToolbarOrder = (ToolbarAction[])ToolbarOrder.Clone(), Connections = Connections.Select(c => c.Clone()).ToList() };
        }
    }

    internal interface IConfigurationFile
    {
        ConnectionConfiguration Load();
        void Save(ConnectionConfiguration configuration);
    }

    internal sealed class XmlConfigurationFile : IConfigurationFile
    {
        private readonly string path;
        public XmlConfigurationFile(string path) { this.path = path; }
        public ConnectionConfiguration Load()
        {
            if (!File.Exists(path)) return new ConnectionConfiguration();
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1048576 };
            using (var reader = XmlReader.Create(path, settings))
            {
                try { reader.MoveToContent(); }
                catch (XmlException exception) { throw new InvalidOperationException("模型连接配置无效。", exception); }
                bool legacy = reader.GetAttribute("Version") == null;
                var config = (ConnectionConfiguration)new XmlSerializer(typeof(ConnectionConfiguration)).Deserialize(reader);
                if (legacy) config.Version = 1;
                if ((config.Version != 1 && config.Version != 2) || !Enum.IsDefined(typeof(TranslationTarget), config.TranslationTarget) || !Enum.IsDefined(typeof(ThemePreference), config.ThemePreference) || !ToolbarLayout.IsValid(config.ToolbarOrder))
                    throw new InvalidDataException("模型连接配置无效。");
                foreach (var connection in config.Connections) connection.Validate();
                if (config.Version == 1)
                {
                    if (config.Connections.Count > 5 || config.Connections.GroupBy(c => c.Provider).Any(g => g.Count() > 1) || !Enum.IsDefined(typeof(Provider), config.LegacyCurrentProvider))
                        throw new InvalidDataException("旧模型连接配置无效。");
                }
                else
                {
                    foreach (var connection in config.Connections)
                    {
                        Guid id;
                        if (!Guid.TryParseExact(connection.Id, "N", out id)) throw new InvalidDataException("模型连接编号无效。");
                        connection.Id = id.ToString("N");
                        connection.ValidateName();
                    }
                    if (!string.IsNullOrEmpty(config.CurrentConnectionId))
                    {
                        Guid current;
                        if (!Guid.TryParseExact(config.CurrentConnectionId, "N", out current)) throw new InvalidDataException("当前模型连接编号无效。");
                        config.CurrentConnectionId = current.ToString("N");
                    }
                    if (config.Connections.GroupBy(c => c.Id).Any(g => g.Count() > 1) || config.Connections.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1) ||
                        (!string.IsNullOrEmpty(config.CurrentConnectionId) && config.Active == null))
                        throw new InvalidDataException("模型连接配置无效。");
                }
                return config;
            }
        }

        public void Save(ConnectionConfiguration configuration)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new XmlSerializer(typeof(ConnectionConfiguration)).Serialize(stream, configuration);
                    stream.Flush(true);
                }
                if (File.Exists(path))
                {
                    // Windows can transiently fail to remove the replaced destination
                    // even when both files are writable. Retry the same atomic operation;
                    // never delete the original or downgrade to a non-atomic overwrite.
                    for (int attempt = 0; ; attempt++)
                    {
                        try { File.Replace(temp, path, null); break; }
                        catch (IOException error) when ((error.HResult & 0xffff) == 1175 && attempt < 3)
                        { System.Threading.Thread.Sleep(20 * (attempt + 1)); }
                    }
                }
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal sealed class ConnectionStore
    {
        private readonly IConfigurationFile file;
        private readonly ICredentialStore credentials;
        public ConnectionConfiguration Configuration { get; private set; }
        internal string MigrationWarning { get; private set; }
        public ConnectionStore(IConfigurationFile file, ICredentialStore credentials)
        {
            this.file = file;
            this.credentials = credentials;
            Configuration = file.Load();
            if (Configuration.Version == 1) MigrateLegacyConnections();
        }

        private void MigrateLegacyConnections()
        {
            var next = Configuration.Clone();
            next.Version = 2;
            next.CurrentConnectionId = null;
            var written = new List<string>();
            var oldTargets = new List<string>();
            try
            {
                foreach (var connection in next.Connections)
                {
                    connection.Id = Guid.NewGuid().ToString("N");
                    int length = Math.Min(50, connection.Model.Length);
                    if (char.IsHighSurrogate(connection.Model[length - 1])) length--;
                    string model = connection.Model.Length > length ? connection.Model.Substring(0, length).TrimEnd() + "…" : connection.Model;
                    connection.Name = Connection.ProviderLabel(connection.Provider) + " · " + model;
                    if (connection.Provider == next.LegacyCurrentProvider) next.CurrentConnectionId = connection.Id;
                    string oldTarget = "Jupang/" + connection.Provider + "/" + Uri.EscapeDataString(Connection.NormalizeAddress(connection.BaseAddress));
                    string key = credentials.Read(oldTarget);
                    if (key != null)
                    {
                        credentials.Write(connection.CredentialTarget, key);
                        written.Add(connection.CredentialTarget);
                    }
                    oldTargets.Add(oldTarget);
                }
                file.Save(next);
            }
            catch
            {
                foreach (string target in written) credentials.Delete(target);
                throw;
            }
            Configuration = next;
            foreach (string target in oldTargets)
            {
                try { credentials.Delete(target); }
                catch (System.ComponentModel.Win32Exception) { MigrationWarning = "模型已升级，但旧凭据未能清理。请在 Windows 凭据管理器中删除旧的 Jupang/服务商/地址条目，保留含连接编号的条目。"; }
            }
        }

        // A blank password keeps only this connection's exact provider and endpoint credential.
        public string Save(Connection draft, string password)
        {
            var connection = draft.Clone();
            connection.ValidateName();
            if (Configuration.Connections.Any(c => c.Id != connection.Id && string.Equals(c.Name, connection.Name, StringComparison.OrdinalIgnoreCase)))
                throw new ConnectionInputException(ConnectionField.Name, "已有同名连接，请换一个名称。");
            connection.Validate();
            password = NormalizeKey(password);
            var oldConnection = Configuration.Connections.FirstOrDefault(c => c.Id == connection.Id);
            if (string.IsNullOrEmpty(connection.Id)) connection.Id = Guid.NewGuid().ToString("N");
            else if (oldConnection == null) throw new ArgumentException("此模型连接已不存在，请重新新增。");
            string target = connection.CredentialTarget;
            string previousKey = credentials.Read(target);
            if (string.IsNullOrWhiteSpace(password) && previousKey == null)
                throw new ConnectionInputException(ConnectionField.Key, "请填写此地址的 API Key。");
            var next = Configuration.Clone();
            next.Connections.RemoveAll(c => c.Id == connection.Id);
            next.Connections.Add(connection);
            next.CurrentConnectionId = connection.Id;
            bool wroteKey = !string.IsNullOrWhiteSpace(password);
            if (wroteKey) credentials.Write(target, password);
            try { file.Save(next); }
            catch
            {
                if (wroteKey)
                {
                    if (previousKey == null) credentials.Delete(target);
                    else credentials.Write(target, previousKey);
                }
                throw;
            }
            Configuration = next;
            if (oldConnection != null && oldConnection.CredentialTarget != target)
            {
                try { credentials.Delete(oldConnection.CredentialTarget); }
                catch (System.ComponentModel.Win32Exception) { return "连接已保存，但此连接旧地址的凭据未能移除。请在 Windows 凭据管理器中删除 Jupang/" + connection.Id + "/ 下的旧地址条目。"; }
            }
            return null;
        }

        public void SelectConnection(string id)
        {
            if (!Configuration.Connections.Any(c => c.Id == id)) throw new ArgumentException("请选择已保存的模型连接。");
            if (Configuration.CurrentConnectionId == id) return;
            var next = Configuration.Clone();
            next.CurrentConnectionId = id;
            file.Save(next);
            Configuration = next;
        }

        public void Remove(string id)
        {
            var connection = Configuration.Connections.FirstOrDefault(c => c.Id == id);
            if (connection == null) throw new ArgumentException("此模型连接已不存在。");
            var next = Configuration.Clone();
            next.Connections.RemoveAll(c => c.Id == id);
            if (next.CurrentConnectionId == id) next.CurrentConnectionId = null;
            string target = connection.CredentialTarget;
            string previousKey = credentials.Read(target);
            credentials.Delete(target);
            try { file.Save(next); }
            catch
            {
                if (previousKey != null) credentials.Write(target, previousKey);
                throw;
            }
            Configuration = next;
        }

        public void SaveThemePreference(ThemePreference preference)
        {
            if (!Enum.IsDefined(typeof(ThemePreference), preference)) throw new ArgumentOutOfRangeException("preference");
            var next = Configuration.Clone();
            next.ThemePreference = preference;
            file.Save(next);
            Configuration = next;
        }

        public void SaveTranslationTarget(TranslationTarget target)
        {
            if (!Enum.IsDefined(typeof(TranslationTarget), target)) throw new ArgumentOutOfRangeException("target");
            var next = Configuration.Clone();
            next.TranslationTarget = target;
            file.Save(next);
            Configuration = next;
        }

        internal void SaveReadingSize(int size)
        {
            if (size == Configuration.ReadingSize) return;
            var next = Configuration.Clone();
            next.ReadingSize = size;
            file.Save(next);
            Configuration = next;
        }

        public void SaveToolbarOrder(ToolbarAction[] order)
        {
            if (!ToolbarLayout.IsValid(order)) throw new ArgumentException("浮条须包含翻译、解释和复制，且各出现一次。", "order");
            var next = Configuration.Clone();
            next.ToolbarOrder = (ToolbarAction[])order.Clone();
            file.Save(next);
            Configuration = next;
        }

        public string ReadActiveKey() { return Configuration.Active == null ? null : credentials.Read(Configuration.Active.CredentialTarget); }
        internal string ReadKey(Connection connection, string password)
        {
            password = NormalizeKey(password);
            if (!string.IsNullOrWhiteSpace(password)) return password;
            var saved = Configuration.Connections.FirstOrDefault(c => c.Id == connection.Id);
            if (saved != null && saved.CredentialTarget == connection.CredentialTarget)
            {
                string key = credentials.Read(saved.CredentialTarget);
                if (!string.IsNullOrWhiteSpace(key)) return key;
            }
            throw new ConnectionInputException(ConnectionField.Key, "请填写此地址的 API Key。");
        }
        private static string NormalizeKey(string password)
        {
            string value = (password ?? "").Trim();
            // CRED_MAX_CREDENTIAL_BLOB_SIZE is 2,560 bytes. We persist UTF-16.
            if (value.Length > 1280) throw new ConnectionInputException(ConnectionField.Key, "API Key 超过 Windows 凭据长度上限，请检查粘贴的内容。");
            if (value.Any(char.IsWhiteSpace) || value.Any(char.IsControl))
                throw new ConnectionInputException(ConnectionField.Key, "API Key 中含有空格或换行，请检查粘贴的内容。");
            return value;
        }
        public bool HasKey(Connection connection)
        {
            if (string.IsNullOrEmpty(connection.Id) || string.IsNullOrWhiteSpace(connection.BaseAddress)) return false;
            return credentials.Exists(connection.CredentialTarget);
        }
    }
}
