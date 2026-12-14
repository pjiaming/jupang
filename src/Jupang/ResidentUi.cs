using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Jupang
{
    internal enum ResidentCommand { Selection = 1, Settings = 2, Dismiss = 4, Theme, Order, Shutdown, CancelSettings }
    internal enum ResidentEvent { State = 1, Configuration, SaveFailed, ExitHost, Presented, SettingsPresented }
    internal interface IResidentUi
    {
        event Action<ResidentCommand, BinaryReader> Received;
        void Start();
        void Send(ResidentEvent kind, int value = 0);
    }

    internal sealed class ResidentUi : IResidentUi, IDisposable
    {
        private const int Version = 1, MaxPacket = 32 * 1024 * 1024;
        private readonly AnonymousPipeClientStream input, output;
        private readonly BinaryWriter events;
        private readonly Process parent;
        private readonly Dispatcher dispatcher;
        private readonly object gate = new object();
        private volatile bool disposed;
        public event Action<ResidentCommand, BinaryReader> Received;
        internal ResidentUi(string parentId, string readHandle, string writeHandle, Dispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
            parent = Process.GetProcessById(int.Parse(parentId, System.Globalization.CultureInfo.InvariantCulture));
            input = new AnonymousPipeClientStream(PipeDirection.In, readHandle);
            output = new AnonymousPipeClientStream(PipeDirection.Out, writeHandle);
            events = new BinaryWriter(output);
        }
        internal uint ParentId { get { return (uint)parent.Id; } }
        public void Start()
        {
            var reader = new Thread(() =>
            {
                try
                {
                    using (var incoming = new BinaryReader(input))
                    {
                        while (true)
                        {
                            int version = incoming.ReadInt32(), kind = incoming.ReadInt32(), count = incoming.ReadInt32();
                            if (version != Version || !Enum.IsDefined(typeof(ResidentCommand), kind) || count < 0 || count > MaxPacket) throw new InvalidDataException();
                            byte[] bytes = incoming.ReadBytes(count);
                            if (bytes.Length != count) throw new EndOfStreamException();
                            dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (disposed) return;
                                try
                                {
                                    using (var packet = new BinaryReader(new MemoryStream(bytes, false)))
                                    {
                                        var handler = Received;
                                        if (handler != null) handler((ResidentCommand)kind, packet);
                                        if (packet.BaseStream.Position != packet.BaseStream.Length) throw new InvalidDataException();
                                    }
                                }
                                catch (Exception error) when (error is IOException || error is ArgumentException || error is OverflowException)
                                { Application.Current.Shutdown(1); }
                            }));
                        }
                    }
                }
                catch (Exception error) when (error is IOException || error is ObjectDisposedException)
                { if (!disposed && !dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown())); }
            }) { IsBackground = true, Name = "Jupang resident commands" };
            reader.Start();
        }
        public void Send(ResidentEvent kind, int value = 0)
        {
            lock (gate)
            {
                if (disposed) return;
                try { events.Write(Version); events.Write((int)kind); events.Write(value); events.Flush(); }
                catch (IOException) { dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown())); }
            }
        }
        internal static SelectionSnapshot ReadSelection(BinaryReader packet)
        {
            var selection = new SelectionSnapshot { SourceWindow = new IntPtr(packet.ReadInt64()), Gesture = packet.ReadInt64() };
            selection.Start = ReadPoint(packet); selection.Release = ReadPoint(packet);
            selection.Anchor = ReadRect(packet); selection.Exclusion = ReadRect(packet);
            int characters = packet.ReadInt32();
            if (characters == -1) return selection; // Oversized selection, no text in the packet.
            if (characters < 0 || characters > (packet.BaseStream.Length - packet.BaseStream.Position) / 2) throw new InvalidDataException();
            byte[] text = packet.ReadBytes(checked(characters * 2));
            selection.Text = System.Text.Encoding.Unicode.GetString(text);
            return selection;
        }
        private static Point ReadPoint(BinaryReader packet)
        {
            double x = packet.ReadDouble(), y = packet.ReadDouble();
            if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(y) || double.IsInfinity(y)) throw new InvalidDataException();
            return new Point(x, y);
        }
        private static Rect ReadRect(BinaryReader packet)
        {
            Point start = ReadPoint(packet), size = ReadPoint(packet);
            if (size.X < 0 || size.Y < 0) throw new InvalidDataException();
            return size.X == 0 || size.Y == 0 ? Rect.Empty : new Rect(start.X, start.Y, size.X, size.Y);
        }
        public void Dispose()
        {
            lock (gate) { if (disposed) return; disposed = true; output.Dispose(); }
            input.Dispose(); parent.Dispose();
        }
    }
}
