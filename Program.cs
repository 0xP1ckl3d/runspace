// Program.cs — .NET Framework 4.8
// Production-Ready PowerShell Runspace Console
// - Stdout default (-out <path> writes to file)
// - Help when no args
// - Multiple -script/-file/-url in order; each executes sequentially (bypass first affects later loads)
// - Optional -call <FunctionName>
// - -require-full exits early if LanguageMode != FullLanguage
// - Interactive REPL (-i): history, Tab completion (cd paths vs commands), prompt "<CWD> [Lang] PS>"
// - Streams: Warning/Verbose/Debug/Error drained; Progress suppressed
// - URL loader with connect-timeout only; TLS 1.2 forced
// - Ctrl+C clears current line (does not exit)
// - Custom PSHost enables interactive prompts (Read-Host, Get-Credential, $host.UI.*)

using System;
using System.IO;
using System.Text;
using System.Net;
using System.Threading;
using System.Globalization;
using System.Security;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Management.Automation.Host;
using System.Linq;

namespace Bypass
{
    // ---------- Minimal interactive console host ----------
    internal sealed class ConsoleHost : PSHost
    {
        private readonly Guid _id = Guid.NewGuid();
        private readonly ConsolePSHostUI _ui = new ConsolePSHostUI();

        public override CultureInfo CurrentCulture => CultureInfo.CurrentCulture;
        public override CultureInfo CurrentUICulture => CultureInfo.CurrentUICulture;
        public override Guid InstanceId => _id;
        public override string Name => "RunspaceConsoleHost";
        public override Version Version => new Version(1, 0);
        public override PSHostUserInterface UI => _ui;

        public override void EnterNestedPrompt() { }
        public override void ExitNestedPrompt() { }
        public override void NotifyBeginApplication() { }
        public override void NotifyEndApplication() { }
        public override void SetShouldExit(int exitCode) { }
    }

    internal sealed class ConsolePSHostUI : PSHostUserInterface
    {
        private readonly ConsolePSHostRawUI _raw = new ConsolePSHostRawUI();
        public override PSHostRawUserInterface RawUI => _raw;

        public override void Write(ConsoleColor fg, ConsoleColor bg, string value)
        {
            var oldFg = Console.ForegroundColor; var oldBg = Console.BackgroundColor;
            try { Console.ForegroundColor = fg; Console.BackgroundColor = bg; Console.Write(value); }
            finally { Console.ForegroundColor = oldFg; Console.BackgroundColor = oldBg; }
        }
        public override void Write(string value) => Console.Write(value);
        public override void WriteLine(string value) => Console.WriteLine(value);
        public override void WriteErrorLine(string value) { var c = Console.ForegroundColor; Console.ForegroundColor = ConsoleColor.Red; Console.WriteLine(value); Console.ForegroundColor = c; }
        public override void WriteDebugLine(string message) { var c = Console.ForegroundColor; Console.ForegroundColor = ConsoleColor.Cyan; Console.WriteLine(message); Console.ForegroundColor = c; }
        public override void WriteVerboseLine(string message) { var c = Console.ForegroundColor; Console.ForegroundColor = ConsoleColor.Gray; Console.WriteLine(message); Console.ForegroundColor = c; }
        public override void WriteWarningLine(string message) { var c = Console.ForegroundColor; Console.ForegroundColor = ConsoleColor.Yellow; Console.WriteLine(message); Console.ForegroundColor = c; }

        public override void WriteLine() => Console.WriteLine();

        public override void WriteProgress(long sourceId, ProgressRecord record) { }

        public override string ReadLine() => Console.ReadLine() ?? "";

        public override SecureString ReadLineAsSecureString()
        {
            var s = new SecureString();
            for (; ; )
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); break; }
                if (key.Key == ConsoleKey.Backspace) { if (s.Length > 0) { s.RemoveAt(s.Length - 1); Console.Write("\b \b"); } continue; }
                if (key.KeyChar != '\0') { s.AppendChar(key.KeyChar); Console.Write('*'); }
            }
            s.MakeReadOnly(); return s;
        }

        public override Dictionary<string, PSObject> Prompt(string caption, string message, Collection<FieldDescription> descriptions)
        {
            if (!string.IsNullOrEmpty(caption)) WriteLine(caption);
            if (!string.IsNullOrEmpty(message)) WriteLine(message);
            var dict = new Dictionary<string, PSObject>();
            foreach (var f in descriptions)
            {
                Write($"{f.Name}: ");
                var input = ReadLine();
                dict[f.Name] = PSObject.AsPSObject(input);
            }
            return dict;
        }

        public override int PromptForChoice(string caption, string message, Collection<ChoiceDescription> choices, int defaultChoice)
        {
            if (!string.IsNullOrEmpty(caption)) WriteLine(caption);
            if (!string.IsNullOrEmpty(message)) WriteLine(message);
            for (int i = 0; i < choices.Count; i++) WriteLine($"[{i}] {choices[i].Label}");
            Write($"Default [{defaultChoice}]: ");
            var line = ReadLine();
            return int.TryParse(line, out var sel) && sel >= 0 && sel < choices.Count ? sel : defaultChoice;
        }

        public override PSCredential PromptForCredential(string caption, string message, string userName, string targetName)
        {
            WriteLine(caption); WriteLine(message);
            Write("Username: "); var u = ReadLine();
            Write("Password: "); var p = ReadLineAsSecureString();
            return new PSCredential(string.IsNullOrEmpty(u) ? userName : u, p);
        }
        public override PSCredential PromptForCredential(string caption, string message, string userName, string targetName, PSCredentialTypes t, PSCredentialUIOptions o)
            => PromptForCredential(caption, message, userName, targetName);
    }

    internal sealed class ConsolePSHostRawUI : PSHostRawUserInterface
    {
        public override ConsoleColor BackgroundColor { get => Console.BackgroundColor; set => Console.BackgroundColor = value; }
        public override ConsoleColor ForegroundColor { get => Console.ForegroundColor; set => Console.ForegroundColor = value; }
        public override Coordinates CursorPosition { get => new Coordinates(Console.CursorLeft, Console.CursorTop); set { try { Console.SetCursorPosition(value.X, value.Y); } catch { } } }
        public override Coordinates WindowPosition { get => new Coordinates(0, 0); set { } }
        public override int CursorSize { get => Console.CursorSize; set { try { Console.CursorSize = Math.Max(1, Math.Min(100, value)); } catch { } } }
        public override Size BufferSize { get => new Size(Console.BufferWidth, Console.BufferHeight); set { try { Console.SetBufferSize(Math.Max(1, value.Width), Math.Max(1, value.Height)); } catch { } } }
        public override Size WindowSize { get => new Size(Console.WindowWidth, Console.WindowHeight); set { try { Console.SetWindowSize(Math.Max(1, value.Width), Math.Max(1, value.Height)); } catch { } } }
        public override Size MaxPhysicalWindowSize => new Size(Console.LargestWindowWidth, Console.LargestWindowHeight);
        public override Size MaxWindowSize => new Size(Console.LargestWindowWidth, Console.LargestWindowHeight);
        public override string WindowTitle { get => Console.Title; set => Console.Title = value ?? ""; }

        public override KeyInfo ReadKey(ReadKeyOptions options)
        {
            var noEcho = (options & ReadKeyOptions.NoEcho) == ReadKeyOptions.NoEcho;
            var key = Console.ReadKey(noEcho);
            ControlKeyStates mods = 0;
            if ((key.Modifiers & ConsoleModifiers.Control) != 0) mods |= ControlKeyStates.RightCtrlPressed;
            if ((key.Modifiers & ConsoleModifiers.Shift) != 0) mods |= ControlKeyStates.ShiftPressed;
            if ((key.Modifiers & ConsoleModifiers.Alt) != 0) mods |= ControlKeyStates.RightAltPressed;
            return new KeyInfo((int)key.Key, key.KeyChar, mods, (options & ReadKeyOptions.IncludeKeyDown) == ReadKeyOptions.IncludeKeyDown);
        }

        public override void FlushInputBuffer() { }
        public override BufferCell[,] GetBufferContents(Rectangle r) => new BufferCell[0, 0];
        public override void SetBufferContents(Coordinates origin, BufferCell[,] contents) { }
        public override void SetBufferContents(Rectangle r, BufferCell fill) { }
        public override void ScrollBufferContents(Rectangle source, Coordinates dest, Rectangle clip, BufferCell fill) { }
        public override bool KeyAvailable
        {
            get { try { return Console.KeyAvailable; } catch { return false; } }
        }
    }

    // ---------- Program ----------
    internal class Program
    {
        private sealed class Loader { public string Mode; public string Payload; }
        private const int DefaultConnectTimeoutMs = 6000;
        private const int MaxTabCompletionResults = 50;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 0) { PrintBanner(); PrintHelp(); return 0; }

            Console.OutputEncoding = Encoding.UTF8;
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; };
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            string outPath = null, callAfter = null;
            bool interactive = false, requireFull = false, noBanner = false;
            var loaders = new List<Loader>();

            // Parse args (order matters; flags may repeat)
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.Equals("-out", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) { outPath = args[++i]; continue; }
                if (a.Equals("-script", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) { loaders.Add(new Loader { Mode = "script", Payload = args[++i] }); continue; }
                if (a.Equals("-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) { loaders.Add(new Loader { Mode = "file", Payload = args[++i] }); continue; }
                if (a.Equals("-url", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) { loaders.Add(new Loader { Mode = "url", Payload = args[++i] }); continue; }
                if (a.Equals("-call", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) { callAfter = args[++i]; continue; }
                if (a.Equals("-i", StringComparison.OrdinalIgnoreCase) || a.Equals("--interactive", StringComparison.OrdinalIgnoreCase)) { interactive = true; continue; }
                if (a.Equals("-require-full", StringComparison.OrdinalIgnoreCase)) { requireFull = true; continue; }
                if (a.Equals("-no-banner", StringComparison.OrdinalIgnoreCase)) { noBanner = true; continue; }
            }

            if (loaders.Count == 0 && !interactive)
                loaders.Add(new Loader { Mode = "script", Payload = "$ExecutionContext.SessionState.LanguageMode" });

            TextWriter outWriter = null;
            Runspace rs = null;

            try
            {
                // Banner
                if (interactive && !noBanner) PrintBanner();

                // Output
                if (interactive || string.IsNullOrEmpty(outPath)) outWriter = Console.Out;
                else
                {
                    var outFull = Path.GetFullPath(outPath);
                    var outDir = Path.GetDirectoryName(outFull);
                    if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
                    outWriter = new StreamWriter(outFull, false, new UTF8Encoding(false));
                }

                // Runspace with custom host (for interactive prompts)
                var host = new ConsoleHost();
                var iss = InitialSessionState.CreateDefault();
                rs = RunspaceFactory.CreateRunspace(host, iss);
                rs.ApartmentState = ApartmentState.STA;
                rs.ThreadOptions = PSThreadOptions.UseCurrentThread;
                rs.Open();

                // Preferences
                rs.SessionStateProxy.SetVariable("ProgressPreference", "SilentlyContinue");
                rs.SessionStateProxy.SetVariable("WarningPreference", "Continue");
                rs.SessionStateProxy.SetVariable("VerbosePreference", "SilentlyContinue");
                rs.SessionStateProxy.SetVariable("DebugPreference", "SilentlyContinue");

                // Early exit if required
                if (requireFull && rs.SessionStateProxy.LanguageMode != PSLanguageMode.FullLanguage)
                {
                    var msg = "LanguageMode is " + rs.SessionStateProxy.LanguageMode + ". Device policy likely enforces ConstrainedLanguage. Exiting due to -require-full.";
                    if (outWriter == Console.Out) Console.Error.WriteLine(msg); else outWriter.WriteLine(msg);
                    return 2;
                }

                using (var ps = PowerShell.Create())
                {
                    ps.Runspace = rs;

                    // Header
                    if (!interactive)
                    {
                        outWriter.WriteLine("Language Mode: " + rs.SessionStateProxy.LanguageMode);
                        outWriter.WriteLine(new string('-', 60));
                    }
                    else
                    {
                        Console.WriteLine("Language Mode: " + rs.SessionStateProxy.LanguageMode);
                        if (loaders.Count > 0) Console.WriteLine("Loading scripts...");
                    }

                    // Execute loaders sequentially (global scope, AMSI-first honoured)
                    foreach (var l in loaders)
                    {
                        try
                        {
                            string text = ResolveScriptText(l.Mode, l.Payload);
                            ps.Commands.Clear();
                            // Use WrapForGlobalScope instead of WrapForCapture to ensure functions are loaded into global scope
                            ps.AddScript(WrapForGlobalScope(text), false);
                            var res = ps.Invoke();
                            if (res != null) foreach (var r in res) outWriter.Write(r?.ToString());
                            DrainStreamsToWriter(ps, outWriter);
                            if (outWriter != Console.Out) outWriter.WriteLine();
                        }
                        catch (Exception ex)
                        {
                            var errorMsg = $"Error loading {l.Mode} '{l.Payload}': {ex.Message}";
                            if (interactive) Console.WriteLine(errorMsg); else outWriter.WriteLine(errorMsg);
                        }
                    }

                    // Optional call
                    if (!string.IsNullOrEmpty(callAfter))
                    {
                        try
                        {
                            ps.Commands.Clear();
                            ps.AddScript(WrapForCapture(callAfter), false);
                            var res2 = ps.Invoke();
                            if (res2 != null) foreach (var r in res2) outWriter.Write(r?.ToString());
                            DrainStreamsToWriter(ps, outWriter);
                            if (outWriter != Console.Out) outWriter.WriteLine();
                        }
                        catch (Exception ex)
                        {
                            var errorMsg = $"Error calling function '{callAfter}': {ex.Message}";
                            if (interactive) Console.WriteLine(errorMsg); else outWriter.WriteLine(errorMsg);
                        }
                    }

                    outWriter.Flush();

                    // REPL
                    if (interactive)
                    {
                        if (loaders.Count > 0) Console.WriteLine("Scripts loaded. Entering interactive mode...\n");
                        RunInteractive(ps, rs);
                    }
                }

                return 0;
            }
            catch (Exception ex)
            {
                if (outWriter != null) outWriter.WriteLine("Exception: " + ex.GetType().Name + ": " + ex.Message);
                else Console.Error.WriteLine("Exception: " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
            finally
            {
                try { if (rs != null) rs.Close(); } catch { }
                try { if (outWriter != null && outWriter != Console.Out) outWriter.Dispose(); } catch { }
            }
        }

        // ---------- Interactive shell ----------
        private static void RunInteractive(PowerShell ps, Runspace rs)
        {
            var history = new List<string>();
            int histIndex = -1;
            for (; ; )
            {
                string prompt = BuildPrompt(ps, rs);
                Console.Write(prompt);
                string line = ReadLineWithHistoryAndTab(ps, rs, history, ref histIndex, prompt);
                if (line == null) break; // EOF
                string cmd = line.Trim();
                if (cmd.Length == 0) continue;
                // built-in commands
                if (string.Equals(cmd, "clear", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cmd, "cls", StringComparison.OrdinalIgnoreCase))
                { Console.Clear(); continue; }
                if (string.Equals(cmd, "exit", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cmd, "quit", StringComparison.OrdinalIgnoreCase))
                    break;
                // Add to history if not duplicate
                if (history.Count == 0 || !string.Equals(history[history.Count - 1], cmd, StringComparison.Ordinal))
                    history.Add(cmd);
                histIndex = history.Count;
                try
                {
                    ps.Commands.Clear();
                    // Use Out-String to preserve formatting and line breaks
                    ps.AddScript(cmd + " | Out-String -Width 4096", false);
                    var res = ps.Invoke();
                    if (res != null)
                    {
                        foreach (var r in res)
                        {
                            if (r != null && !string.IsNullOrEmpty(r.ToString()))
                            {
                                // Write the output as-is to preserve formatting
                                Console.Write(r.ToString());
                            }
                        }
                    }
                    DrainStreamsToWriter(ps, Console.Out);
                }
                catch (Exception ex)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"Error: {ex.Message}");
                    Console.ResetColor();
                }
            }
        }

        // Check if a PowerShell script is syntactically complete
        private static bool IsScriptComplete(PowerShell ps, string script)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(script)) return true;

                // Simple checks for incomplete constructs
                script = script.Trim();

                // If the script ends with a line continuation, it's incomplete
                if (script.EndsWith("`")) return false;

                // If the script ends with a pipe, it's incomplete
                if (script.EndsWith("|")) return false;

                // Check for unclosed braces
                int openBraces = script.Count(c => c == '{');
                int closeBraces = script.Count(c => c == '}');
                if (openBraces > closeBraces) return false;

                // Check for unclosed parentheses
                int openParens = script.Count(c => c == '(');
                int closeParens = script.Count(c => c == ')');
                if (openParens > closeParens) return false;

                // Check for unclosed brackets
                int openBrackets = script.Count(c => c == '[');
                int closeBrackets = script.Count(c => c == ']');
                if (openBrackets > closeBrackets) return false;

                // Check for unclosed double quotes
                int doubleQuotes = 0;
                bool inDoubleQuote = false;
                for (int i = 0; i < script.Length; i++)
                {
                    if (script[i] == '"' && (i == 0 || script[i - 1] != '\\'))
                    {
                        inDoubleQuote = !inDoubleQuote;
                        if (inDoubleQuote) doubleQuotes++;
                    }
                }
                if (doubleQuotes % 2 != 0) return false;

                // Check for unclosed single quotes
                int singleQuotes = 0;
                bool inSingleQuote = false;
                for (int i = 0; i < script.Length; i++)
                {
                    if (script[i] == '\'' && (i == 0 || script[i - 1] != '\\'))
                    {
                        inSingleQuote = !inSingleQuote;
                        if (inSingleQuote) singleQuotes++;
                    }
                }
                if (singleQuotes % 2 != 0) return false;

                // Try to parse the script
                ps.Commands.Clear();
                ps.AddScript("[System.Management.Automation.PSParser]::Tokenize(@'\n" + script + "\n'@, [ref]$null) | Out-Null", false);
                ps.Invoke();
                return ps.Streams.Error.Count == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                ps.Commands.Clear();
            }
        }

        // Simple, robust readline that doesn't break with long input
        private static string ReadLineWithHistoryAndTab(PowerShell ps, Runspace rs, List<string> history, ref int histIndex, string prompt)
        {
            var buffer = new StringBuilder();
            bool inMultiline = false;

            for (; ; )
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter)
                {
                    // Check if we should break out of multiline mode
                    if (inMultiline && buffer.ToString().EndsWith(Environment.NewLine))
                    {
                        Console.WriteLine();
                        return buffer.ToString().TrimEnd();
                    }

                    // Check if the script is complete
                    string currentInput = buffer.ToString();
                    if (!inMultiline && IsScriptComplete(ps, currentInput))
                    {
                        Console.WriteLine();
                        return currentInput;
                    }
                    else
                    {
                        // We're in a multiline block, add the newline and continue
                        buffer.Append(Environment.NewLine);
                        Console.WriteLine();
                        inMultiline = true;
                        // Show continuation prompt
                        Console.Write(">> ");
                        continue;
                    }
                }
                if (key.Key == ConsoleKey.C && key.Modifiers.HasFlag(ConsoleModifiers.Control))
                {
                    Console.WriteLine();
                    return "";
                }
                if (key.Key == ConsoleKey.D && key.Modifiers.HasFlag(ConsoleModifiers.Control))
                {
                    if (buffer.Length == 0)
                    {
                        Console.WriteLine();
                        return null;
                    }
                    continue;
                }
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (buffer.Length > 0)
                    {
                        buffer.Length--;
                        Console.Write("\b \b");
                    }
                    continue;
                }
                if (key.Key == ConsoleKey.UpArrow && history.Count > 0)
                {
                    if (histIndex > 0) histIndex--;
                    else histIndex = 0;
                    // Clear current line and rewrite
                    ClearCurrentInput(buffer.Length);
                    buffer.Clear();
                    if (histIndex < history.Count)
                        buffer.Append(history[histIndex]);
                    Console.Write(buffer.ToString());
                    continue;
                }
                if (key.Key == ConsoleKey.DownArrow && history.Count > 0)
                {
                    histIndex++;
                    // Clear current line and rewrite
                    ClearCurrentInput(buffer.Length);
                    buffer.Clear();
                    if (histIndex < history.Count)
                        buffer.Append(history[histIndex]);
                    else
                        histIndex = history.Count;
                    Console.Write(buffer.ToString());
                    continue;
                }
                if (key.Key == ConsoleKey.Tab)
                {
                    string completed = TryComplete(ps, buffer.ToString());
                    if (completed != null && completed != buffer.ToString())
                    {
                        ClearCurrentInput(buffer.Length);
                        buffer.Clear();
                        buffer.Append(completed);
                        Console.Write(buffer.ToString());
                    }
                    continue;
                }
                // Regular character input
                if (char.IsControl(key.KeyChar) && key.KeyChar != '\t') continue;
                buffer.Append(key.KeyChar);
                Console.Write(key.KeyChar);
            }
        }

        private static void ClearCurrentInput(int length)
        {
            for (int i = 0; i < length; i++)
                Console.Write("\b \b");
        }

        private static void RedrawInputLine(string prompt, string input, int cursorPos, int startCol, int startRow)
        {
            try
            {
                // Go back to start of line
                Console.SetCursorPosition(startCol, startRow);

                // Clear the line(s) that the input occupied
                int totalLength = prompt.Length + input.Length;
                int lines = (totalLength / Console.BufferWidth) + 1;

                for (int i = 0; i < lines; i++)
                {
                    Console.Write(new string(' ', Console.BufferWidth));
                    if (i < lines - 1) Console.WriteLine();
                }

                // Return to start and redraw
                Console.SetCursorPosition(startCol, startRow);
                Console.Write(prompt + input);

                // Position cursor correctly
                SetCursorForInput(prompt, cursorPos, startCol, startRow);
            }
            catch
            {
                // Fallback: just position at end
                try { Console.SetCursorPosition(startCol + prompt.Length + input.Length, startRow); } catch { }
            }
        }

        private static void SetCursorForInput(string prompt, int cursorPos, int startCol, int startRow)
        {
            try
            {
                // Simplified cursor positioning that doesn't break with long lines
                int totalChars = prompt.Length + cursorPos;
                int col = totalChars % Console.BufferWidth;
                Console.SetCursorPosition(col, Console.CursorTop);
            }
            catch { }
        }

        private static string BuildPrompt(PowerShell ps, Runspace rs) => GetPromptPath(ps) + " [" + rs.SessionStateProxy.LanguageMode + "] PS> ";

        private static string GetPromptPath(PowerShell ps)
        {
            try
            {
                ps.Commands.Clear();
                ps.AddScript("(Get-Location).Path", false);
                var res = ps.Invoke();
                ps.Commands.Clear(); // Clear for next use
                if (res != null && res.Count > 0) return res[0].ToString();
            }
            catch { }
            return Environment.CurrentDirectory;
        }

        // ---------- Helpers ----------
        private static void DrainStreamsToWriter(PowerShell ps, TextWriter w)
        {
            if (ps.Streams == null) return;
            if (ps.Streams.Warning != null && ps.Streams.Warning.Count > 0)
            { foreach (var rec in ps.Streams.Warning) w.WriteLine(rec.ToString()); ps.Streams.Warning.Clear(); }
            if (ps.Streams.Verbose != null && ps.Streams.Verbose.Count > 0)
            { foreach (var rec in ps.Streams.Verbose) w.WriteLine(rec.ToString()); ps.Streams.Verbose.Clear(); }
            if (ps.Streams.Debug != null && ps.Streams.Debug.Count > 0)
            { foreach (var rec in ps.Streams.Debug) w.WriteLine(rec.ToString()); ps.Streams.Debug.Clear(); }
            if (ps.Streams.Error != null && ps.Streams.Error.Count > 0)
            { foreach (var rec in ps.Streams.Error) w.WriteLine(rec.ToString()); ps.Streams.Error.Clear(); }
        }

        private static string ResolveScriptText(string mode, string payload)
        {
            if (mode == "file") return File.ReadAllText(payload, Encoding.UTF8);
            if (mode == "url") return DownloadWithConnectTimeout(payload, DefaultConnectTimeoutMs);
            return payload ?? string.Empty; // "script"
        }

        private static string WrapForCapture(string script) => "& ([ScriptBlock]::Create(@'\n" + script + "\n'@)) 2>&1 | Out-String -Width 4096";

        // New method for loading scripts into global scope
        private static string WrapForGlobalScope(string script) => ". ([ScriptBlock]::Create(@'\n" + script + "\n'@)) 2>&1 | Out-String -Width 4096";

        private static string DownloadWithConnectTimeout(string url, int connectTimeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = "runspace-host/1.0";
            req.Timeout = connectTimeoutMs;
            req.ReadWriteTimeout = int.MaxValue;
            req.AllowAutoRedirect = true;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        // Enhanced tab completion with limits and better context awareness
        private static string TryComplete(PowerShell ps, string line)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(line)) return line; // Don't complete empty lines

                string trimmed = line.TrimStart();
                string first = GetFirstToken(trimmed);
                string token = GetLastToken(line);

                // Directory-focused commands
                bool pathOnlyContext =
                    first.Equals("cd", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("sl", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("set-location", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("chdir", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("pushd", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("popd", StringComparison.OrdinalIgnoreCase);

                // File/directory listing commands
                bool pathContext = pathOnlyContext ||
                    first.Equals("ls", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("dir", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("gci", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("get-childitem", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("cat", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("type", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("get-content", StringComparison.OrdinalIgnoreCase) ||
                    first.Equals("gc", StringComparison.OrdinalIgnoreCase);

                if (pathContext) return PathComplete(line, token, dirsOnly: pathOnlyContext);

                // Check if token looks like a path
                bool looksPath = !string.IsNullOrEmpty(token) && (
                    token.IndexOf('\\') >= 0 ||
                    token.IndexOf('/') >= 0 ||
                    token.IndexOf(':') >= 0 ||
                    token.StartsWith(".", StringComparison.Ordinal) ||
                    token.StartsWith("~", StringComparison.Ordinal));

                if (looksPath) return PathComplete(line, token, dirsOnly: false);

                // Command completion with limits
                if (string.IsNullOrEmpty(token) || token.Length > 20) return line; // Don't complete very long or empty tokens

                ps.Commands.Clear();
                ps.AddScript($"Get-Command -Name '{EscapeForSingleQuoted(token)}*' -ErrorAction SilentlyContinue | Select-Object -First {MaxTabCompletionResults} -ExpandProperty Name | Sort-Object", false);
                var res = ps.Invoke();
                ps.Commands.Clear(); // Clear for next use

                var matches = new List<string>();
                if (res != null)
                {
                    foreach (var r in res)
                        if (r != null) matches.Add(r.ToString());
                }

                if (matches.Count == 1) return ReplaceLastToken(line, matches[0]);

                if (matches.Count > 1 && matches.Count <= 20) // Only show if reasonable number
                {
                    Console.WriteLine();
                    for (int i = 0; i < Math.Min(matches.Count, 10); i++) // Show max 10
                        Console.WriteLine(matches[i]);
                    if (matches.Count > 10)
                        Console.WriteLine($"... and {matches.Count - 10} more");
                }
            }
            catch { }
            return line;
        }

        private static string PathComplete(string line, string token, bool dirsOnly)
        {
            try
            {
                string dirPart, leaf;

                if (string.IsNullOrEmpty(token)) { dirPart = ".\\"; leaf = ""; }
                else
                {
                    int lastSep = Math.Max(token.LastIndexOf('\\'), token.LastIndexOf('/'));
                    if (lastSep >= 0) { dirPart = token.Substring(0, lastSep + 1); leaf = token.Substring(lastSep + 1); }
                    else { dirPart = ".\\"; leaf = token; }
                }

                string baseDir = dirPart;
                if (!Path.IsPathRooted(baseDir)) baseDir = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, baseDir));

                var matches = new List<string>();

                if (Directory.Exists(baseDir))
                {
                    foreach (var d in Directory.GetDirectories(baseDir))
                    {
                        string name = Path.GetFileName(d);
                        if (name.StartsWith(leaf, StringComparison.OrdinalIgnoreCase))
                            matches.Add(dirPart + name + "\\");

                        if (matches.Count >= MaxTabCompletionResults) break; // Limit results
                    }

                    if (!dirsOnly)
                    {
                        foreach (var f in Directory.GetFiles(baseDir))
                        {
                            string name = Path.GetFileName(f);
                            if (name.StartsWith(leaf, StringComparison.OrdinalIgnoreCase))
                                matches.Add(dirPart + name);

                            if (matches.Count >= MaxTabCompletionResults) break; // Limit results
                        }
                    }
                }

                if (matches.Count == 1)
                {
                    if (string.IsNullOrEmpty(token)) return line + matches[0]; // keep "cd "
                    return ReplaceLastToken(line, matches[0].Contains(" ") ? QuoteIfNeeded(matches[0]) : matches[0]);
                }

                if (matches.Count > 1 && matches.Count <= 20) // Only show if reasonable number
                {
                    Console.WriteLine();
                    for (int i = 0; i < Math.Min(matches.Count, 15); i++) // Show max 15 paths
                        Console.WriteLine(matches[i]);
                    if (matches.Count > 15)
                        Console.WriteLine($"... and {matches.Count - 15} more");
                }
            }
            catch { }
            return line;
        }

        private static string GetFirstToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int i = 0; while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            int start = i; while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
            return start < s.Length ? s.Substring(start, i - start) : "";
        }

        private static string GetLastToken(string line)
        {
            if (string.IsNullOrEmpty(line)) return "";
            int i = line.Length - 1; while (i >= 0 && char.IsWhiteSpace(line[i])) i--;
            if (i < 0) return "";
            int end = i; while (i >= 0 && !char.IsWhiteSpace(line[i])) i--;
            return line.Substring(i + 1, end - i);
        }

        private static string ReplaceLastToken(string line, string replacement)
        {
            if (string.IsNullOrEmpty(line)) return replacement;
            int i = line.Length - 1; while (i >= 0 && char.IsWhiteSpace(line[i])) i--;
            if (i < 0) return replacement;
            int end = i; while (i >= 0 && !char.IsWhiteSpace(line[i])) i--;
            return line.Substring(0, i + 1) + replacement;
        }

        private static string QuoteIfNeeded(string s) => s.IndexOf(' ') >= 0 ? "\"" + s + "\"" : s;
        private static string EscapeForSingleQuoted(string s) => s?.Replace("'", "''") ?? "";

        private static void PrintBanner()
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine(@"
    ██████╗ ██╗   ██╗███╗   ██╗███████╗██████╗  █████╗  ██████╗███████╗
    ██╔══██╗██║   ██║████╗  ██║██╔════╝██╔══██╗██╔══██╗██╔════╝██╔════╝
    ██████╔╝██║   ██║██╔██╗ ██║███████╗██████╔╝███████║██║     █████╗  
    ██╔══██╗██║   ██║██║╚██╗██║╚════██║██╔═══╝ ██╔══██║██║     ██╔══╝  
    ██║  ██║╚██████╔╝██║ ╚████║███████║██║     ██║  ██║╚██████╗███████╗
    ╚═╝  ╚═╝ ╚═════╝ ╚═╝  ╚═══╝╚══════╝╚═╝     ╚═╝  ╚═╝ ╚═════╝╚══════╝");
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("                    PowerShell FullLanguage Console v1.0");
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.WriteLine("                      Advanced Runspace Environment");
            Console.ResetColor();
            Console.WriteLine();
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Usage: runspace.exe [options]");
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("Options (order matters; flags may repeat):");
            Console.ResetColor();
            Console.WriteLine("  -script \"<code>\"     Add inline PowerShell code");
            Console.WriteLine("  -file   <path>       Add a local .ps1 script file");
            Console.WriteLine("  -url    <url>        Add a script fetched from URL");
            Console.WriteLine("  -call   <func>       Call function after all loads");
            Console.WriteLine("  -out    <path>       Write output to file (default: stdout)");
            Console.WriteLine("  -i                   Interactive REPL after loads");
            Console.WriteLine("  -require-full        Exit early if LanguageMode != FullLanguage");
            Console.WriteLine("  -no-banner           Suppress banner in interactive mode");
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("Examples:");
            Console.ResetColor();
            Console.WriteLine("  runspace.exe -i");
            Console.WriteLine("  runspace.exe -script \"Get-Date\" -i");
            Console.WriteLine("  runspace.exe -file C:\\temp\\AMSIBypass.ps1 -i");
            Console.WriteLine("  runspace.exe -url https://example.com/script.ps1 -call Invoke-AllChecks -i");
            Console.WriteLine("  runspace.exe -file C:\\tools\\PowerUp.ps1 -call Invoke-AllChecks -out results.txt");
            Console.WriteLine("  runspace.exe -script \"Import-Module .\\MyModule.psm1\" -i");
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("Interactive Features:");
            Console.ResetColor();
            Console.WriteLine("  • Tab completion for commands, paths, and parameters");
            Console.WriteLine("  • Command history with Up/Down arrows");
            Console.WriteLine("  • Ctrl+C to cancel current line");
            Console.WriteLine("  • Ctrl+D or 'exit' to quit");
            Console.WriteLine("  • All loaded functions and modules remain available");
            Console.WriteLine();
        }
    }
}