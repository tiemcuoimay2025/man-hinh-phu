using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace SecondScreen
{
    internal sealed class ConsoleSession : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct Coord { public short Columns, Rows; }
        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfo
        {
            public int Size;
            public IntPtr Reserved, Desktop, Title;
            public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
            public short ShowWindow, ReservedSize;
            public IntPtr ReservedBytes, Input, Output, Error;
        }
        [StructLayout(LayoutKind.Sequential)] private struct StartupInfoEx { public StartupInfo Basic; public IntPtr Attributes; }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr Process, Thread; public int Pid, Tid; }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr security, int size);
        [DllImport("kernel32.dll")] private static extern int CreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr console);
        [DllImport("kernel32.dll")] private static extern void ClosePseudoConsole(IntPtr console);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr bytes);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr required);
        [DllImport("kernel32.dll")] private static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string application, StringBuilder command, IntPtr procSecurity, IntPtr threadSecurity,
            bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfoEx info, out ProcessInfo result);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr handle, uint code);

        private readonly object gate = new object();
        private readonly TerminalScreen display;
        private IntPtr console, process;
        private StreamWriter input;
        private Task reader;
        private bool disposed;

        public ConsoleSession(string executable, string arguments, string directory)
        {
            const short width = 117, height = 45;
            display = new TerminalScreen(width, height);
            SafeFileHandle hostInput = null, hostOutput = null, childInput = null, childOutput = null;
            try
            {
                if (!CreatePipe(out childInput, out hostInput, IntPtr.Zero, 0) || !CreatePipe(out hostOutput, out childOutput, IntPtr.Zero, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                Marshal.ThrowExceptionForHR(CreatePseudoConsole(new Coord { Columns = width, Rows = height }, childInput, childOutput, 0, out console));
                var output = new StreamReader(new FileStream(hostOutput, FileAccess.Read, 4096, false), Encoding.UTF8);
                hostOutput = null;
                reader = Task.Run(() => Drain(output));
                input = new StreamWriter(new FileStream(hostInput, FileAccess.Write, 4096, false), new UTF8Encoding(false)) { AutoFlush = true };
                hostInput = null;
                process = Start(executable, arguments, directory);
            }
            catch
            {
                if (childInput != null) childInput.Dispose();
                if (childOutput != null) childOutput.Dispose();
                Dispose();
                throw;
            }
            finally
            {
                if (hostInput != null) hostInput.Dispose();
                if (hostOutput != null) hostOutput.Dispose();
                if (childInput != null) childInput.Dispose();
                if (childOutput != null) childOutput.Dispose();
            }
        }

        private IntPtr Start(string executable, string arguments, string directory)
        {
            IntPtr bytes = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref bytes);
            IntPtr list = Marshal.AllocHGlobal(bytes);
            bool initialized = false;
            try
            {
                initialized = InitializeProcThreadAttributeList(list, 1, 0, ref bytes);
                if (!initialized || !UpdateProcThreadAttribute(list, 0, new IntPtr(0x20016), console, new IntPtr(IntPtr.Size), IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                var info = new StartupInfoEx { Basic = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfoEx)), Flags = 1, ShowWindow = 0 }, Attributes = list };
                ProcessInfo processInfo;
                var command = new StringBuilder("\"" + executable + "\" " + arguments);
                // These options apply only to the short-lived Claude /usage session.
                // Older CLIs ignore unsupported environment flags instead of failing to start.
                var variables = new System.Collections.Generic.SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach (System.Collections.DictionaryEntry pair in Environment.GetEnvironmentVariables())
                    variables[(string)pair.Key] = (string)pair.Value;
                variables["CLAUDE_CODE_SAFE_MODE"] = "1";
                // /usage needs network access. Respect a user-set traffic policy, but don't impose one.
                var block = new StringBuilder();
                foreach (var pair in variables) block.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
                var env = Marshal.StringToHGlobalUni(block.ToString());
                try
                {
                    if (!CreateProcessW(executable, command, IntPtr.Zero, IntPtr.Zero, false, 0x00080000 | 0x00000400, env, directory, ref info, out processInfo))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                finally { Marshal.FreeHGlobal(env); }
                CloseHandle(processInfo.Thread);
                return processInfo.Process;
            }
            finally
            {
                if (initialized) DeleteProcThreadAttributeList(list);
                Marshal.FreeHGlobal(list);
            }
        }

        private void Drain(StreamReader output)
        {
            try
            {
                using (output)
                {
                    var characters = new char[4096];
                    int count;
                    while ((count = output.Read(characters, 0, characters.Length)) > 0)
                        lock (gate) display.Append(characters, count);
                }
            }
            catch (IOException) { }
        }

        public bool Exited { get { return process == IntPtr.Zero || WaitForSingleObject(process, 0) == 0; } }
        public string Text() { lock (gate) return display.Text(); }
        public void Write(string keys) { input.Write(keys); }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (input != null)
            {
                try { if (!Exited) input.Write("\u001b\u0003\u0003"); input.Dispose(); }
                catch (IOException) { }
            }
            if (process != IntPtr.Zero)
            {
                if (WaitForSingleObject(process, 650) != 0) TerminateProcess(process, 0);
                CloseHandle(process);
            }
            if (console != IntPtr.Zero) ClosePseudoConsole(console);
            if (reader != null) reader.Wait(1000);
        }
    }

    internal sealed class TerminalScreen
    {
        private readonly int width, height;
        private readonly char[][] cells;
        private readonly StringBuilder escape = new StringBuilder();
        private int x, y, savedX, savedY;
        private int state;

        public TerminalScreen(int width, int height)
        {
            this.width = width; this.height = height;
            cells = new char[height][];
            for (int row = 0; row < height; row++) cells[row] = new char[width];
        }

        public void Append(char[] buffer, int count)
        {
            for (int i = 0; i < count; i++)
            {
                char c = buffer[i];
                if (state == 3 || state == 4)
                {
                    if (c == '\a' || (state == 4 && c == '\\')) state = 0;
                    else state = c == '\u001b' ? 4 : 3;
                    continue;
                }
                if (state == 1)
                {
                    state = c == '[' ? 2 : c == ']' || c == 'P' || c == '_' || c == '^' ? 3 : 0;
                    escape.Clear();
                    if (c == '7') { savedX = x; savedY = y; }
                    else if (c == '8') Move(savedX, savedY);
                    else if (c == 'D') LineDown();
                    continue;
                }
                if (state == 2)
                {
                    if (c >= '@' && c <= '~') { Control(c); state = 0; }
                    else if (escape.Length < 100) escape.Append(c);
                    continue;
                }
                if (c == '\u001b') state = 1;
                else if (c == '\r') x = 0;
                else if (c == '\n') LineDown();
                else if (c == '\b') x = Math.Max(0, x - 1);
                else if (c == '\t') x = Math.Min(width - 1, (x / 8 + 1) * 8);
                else if (!char.IsControl(c) && !char.IsLowSurrogate(c) && c != '\uFE0F')
                {
                    if (x >= width) { x = 0; LineDown(); }
                    cells[y][x++] = char.IsHighSurrogate(c) ? ' ' : c;
                }
            }
        }

        private void Move(int column, int row) { x = Math.Min(width - 1, Math.Max(0, column)); y = Math.Min(height - 1, Math.Max(0, row)); }

        private void LineDown()
        {
            if (y < height - 1) { y++; return; }
            Scroll(1);
        }

        private void Scroll(int lines)
        {
            lines = Math.Min(height, Math.Max(-height, lines));
            if (lines > 0)
            {
                Array.Copy(cells, lines, cells, 0, height - lines);
                for (int i = height - lines; i < height; i++) cells[i] = new char[width];
            }
            else if (lines < 0)
            {
                Array.Copy(cells, 0, cells, -lines, height + lines);
                for (int i = 0; i < -lines; i++) cells[i] = new char[width];
            }
        }

        private void Control(char final)
        {
            string sequence = escape.ToString();
            if (sequence.StartsWith("?", StringComparison.Ordinal))
            {
                if (final == 'h' && sequence == "?1049") { Clear(); Move(0, 0); }
                return;
            }
            string[] args = sequence.Split(';');
            int n, second;
            int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out n);
            second = 0;
            if (args.Length > 1) int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out second);
            int count = Math.Max(1, n);
            switch (final)
            {
                case 'A': Move(x, y - count); break;
                case 'B': case 'e': Move(x, y + count); break;
                case 'C': case 'a': Move(x + count, y); break;
                case 'D': Move(x - count, y); break;
                case 'E': Move(0, y + count); break;
                case 'F': Move(0, y - count); break;
                case 'G': case '`': Move(count - 1, y); break;
                case 'd': Move(x, count - 1); break;
                case 'H': case 'f': Move(Math.Max(1, second) - 1, count - 1); break;
                case 's': savedX = x; savedY = y; break;
                case 'u': Move(savedX, savedY); break;
                case 'S': Scroll(count); break;
                case 'T': Scroll(-count); break;
                case 'J':
                    if (n == 2 || n == 3) Clear();
                    if (n == 0) { EraseLine(0); for (int row = y + 1; row < height; row++) Array.Clear(cells[row], 0, width); }
                    if (n == 1) { EraseLine(1); for (int row = 0; row < y; row++) Array.Clear(cells[row], 0, width); }
                    break;
                case 'K': EraseLine(n); break;
                case 'X': Array.Clear(cells[y], x, Math.Min(count, width - x)); break;
            }
        }

        private void Clear() { foreach (char[] row in cells) Array.Clear(row, 0, width); }

        private void EraseLine(int mode)
        {
            if (mode == 0) Array.Clear(cells[y], x, width - x);
            else if (mode == 1) Array.Clear(cells[y], 0, Math.Min(width, x + 1));
            else if (mode == 2) Array.Clear(cells[y], 0, width);
        }

        public string Text() { return string.Join("\n", cells.Select(row => new string(row).Replace('\0', ' ').TrimEnd())); }
    }
}
