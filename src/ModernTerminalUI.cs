using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ModTheDice;
using ModTheDice.Logging;
using ModTheDice.Modding;
using ModTheDice.UI;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Localization.Settings;

namespace ModernConsole
{
    /// <summary>
    /// Modern terminal-grade in-game developer console:
    /// - True Monospace + CJK/Unicode fallback OS dynamic font chain (Cascadia Mono / JetBrains Mono / Consolas + YaHei / Gothic / PingFang / Noto)
    /// - Cross-language UI (auto-follows Unity Localization SelectedLocale) + native IME input support for CJK text
    /// - Rock-solid input refocus after command execution (Enter, Run button, autocomplete click, Ctrl+C/L)
    /// - Tab / Shift+Tab contextual autocomplete with LCP expansion & interactive popup
    /// - Fish/Zsh-style inline ghost suggestions (accept with Right Arrow at end of line)
    /// - Selectable & copyable output area (mouse drag selection + Ctrl+C / Copy Selection / Copy All)
    /// - Prefix-aware Up/Down history + Ctrl+R reverse incremental search + persistent history & aliases
    /// </summary>
    public sealed class ModernTerminalUI : MonoBehaviour
    {
        private const string InputControlName = "ModTheDice_ModernTerminal_Input";
        private const string OutputControlName = "ModTheDice_ModernTerminal_Output";
        private const string ReverseSearchControlName = "ModTheDice_ModernTerminal_ReverseSearch";
        private const int MaxOutputLines = 600;

        private static readonly string[] DefaultMonospacePriority =
        {
            "Sarasa Mono SC",
            "Cascadia Mono",
            "JetBrains Mono",
            "Fira Code",
            "Consolas",
            "DejaVu Sans Mono",
            "Liberation Mono",
            "Menlo",
            "Monaco",
            "Courier New"
        };

        private static readonly string[] CrossLanguageFallbackFonts =
        {
            "Microsoft YaHei UI",
            "Microsoft YaHei",
            "SimHei",
            "Yu Gothic UI",
            "Meiryo",
            "Malgun Gothic",
            "PingFang SC",
            "Hiragino Sans GB",
            "Noto Sans Mono CJK SC",
            "Noto Sans CJK SC",
            "Noto Sans CJK JP",
            "Noto Sans CJK KR",
            "Segoe UI Symbol",
            "Arial Unicode MS"
        };

        private ModContext _ctx = null!;
        private ModernConsoleConfig _cfg = null!;
        private TerminalHistory _history = null!;
        private readonly TerminalAutoComplete _autoComplete = new TerminalAutoComplete();
        private readonly List<string> _lines = new List<string>();
        private readonly Dictionary<string, string> _aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Per-locale UI string bundles loaded from Mods/ModernConsole/localization/<locale>/TerminalUI.json
        private readonly Dictionary<string, Dictionary<string, string>> _uiStrings =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private string _aliasFilePath = "";
        private string _outputText = "";
        private string _filterText = "";
        private string _input = "";
        private string _statusToast = "";
        private float _statusToastUntil;
        private string _activeFontSummary = "Default";

        private bool _isOpen;
        private bool _bannerPrinted;
        // Multi-frame refocus counter guarantees Unity IMGUI reliably returns focus to input after Enter or button click
        private int _refocusFramesRemaining;
        private int _pendingCursorPos = -1;
        private bool _scrollToBottomNextFrame;
        private IMECompositionMode _previousImeMode = IMECompositionMode.Auto;

        // Ctrl+R reverse incremental search state
        private bool _reverseSearchMode;
        private string _reverseQuery = "";
        private int _reverseSkip;
        private string _reverseMatch = "";

        // Window geometry & resize
        private Rect _windowRect = new Rect(60, 60, 940, 560);
        private Vector2 _outputScroll;
        private bool _isResizing;
        private Vector2 _resizeStartMouse;
        private Vector2 _resizeStartSize;

        // Cached dark terminal styles, font & textures
        private bool _stylesReady;
        private int _cachedFontSize;
        private float _cachedOpacity;
        private string _cachedPreferredFont = "";
        private Font? _monoFont;
        private Texture2D? _bgTex;
        private Texture2D? _panelTex;
        private Texture2D? _inputTex;
        private Texture2D? _popupTex;
        private Texture2D? _selectedTex;
        private GUIStyle _windowStyle = null!;
        private GUIStyle _outputStyle = null!;
        private GUIStyle _inputStyle = null!;
        private GUIStyle _ghostStyle = null!;
        private GUIStyle _promptStyle = null!;
        private GUIStyle _popupBoxStyle = null!;
        private GUIStyle _popupItemStyle = null!;
        private GUIStyle _popupSelectedStyle = null!;
        private GUIStyle _hintStyle = null!;
        private GUIStyle _toolbarLabelStyle = null!;
        private GUIStyle _buttonStyle = null!;

        public bool IsOpen => _isOpen;
        public string ActiveFontSummary => _activeFontSummary;

        public void Initialize(ModContext ctx, ModernConsoleConfig cfg)
        {
            _ctx = ctx;
            _cfg = cfg;

            LoadUiLocalizationFiles(ctx.Mod.GetLocalizationPath());

            var dataDir = Path.Combine(BepInEx.Paths.ConfigPath ?? ".", "ModTheDice");
            var histPath = Path.Combine(dataDir, "console_history.txt");
            _aliasFilePath = Path.Combine(dataDir, "console_aliases.json");
            _history = new TerminalHistory(histPath, cfg.MaxHistory, cfg.PersistHistory);
            LoadAliases();

            RegisterTerminalCommands();
        }

        public void Open()
        {
            if (!_isOpen)
            {
                _previousImeMode = Input.imeCompositionMode;
            }
            _isOpen = true;
            if (!_bannerPrinted)
            {
                _bannerPrinted = true;
                AppendOutput(T("banner_ready", $"ModTheDice Modern Terminal v{_ctx.Mod.Version} ready.").Replace("{version}", _ctx.Mod.Version));
                AppendOutput(T("banner_shortcuts", "Shortcuts: [Tab] Autocomplete | [Right] Accept ghost | [Up/Down] Prefix history | [Ctrl+R] Reverse search | [Ctrl+C] Copy/Cancel | [Ctrl+L] Clear | [Enter] Run"));
                AppendOutput(T("banner_hint", "Type 'help' for commands. Use ';' to chain commands (e.g. 'mana Red 1; play_card SampleDiceStrikeCard 0')."));
            }
            Input.imeCompositionMode = IMECompositionMode.On;
            RequestInputFocus();
            _scrollToBottomNextFrame = true;
        }

        public void Close()
        {
            _isOpen = false;
            _reverseSearchMode = false;
            _autoComplete.Reset();
            _refocusFramesRemaining = 0;
            Input.imeCompositionMode = _previousImeMode;
        }

        public void Toggle()
        {
            if (_isOpen) Close();
            else Open();
        }

        private void RequestInputFocus(int cursorPos = -1)
        {
            _refocusFramesRemaining = 3;
            if (cursorPos >= 0) _pendingCursorPos = cursorPos;
        }

        private void RegisterTerminalCommands()
        {
            ConsoleCommands.RegisterCommand("clear", "clear", "Clear terminal output buffer", _ =>
            {
                ClearOutput();
                return "";
            });

            ConsoleCommands.RegisterCommand("cls", "cls", "Alias for clear", _ =>
            {
                ClearOutput();
                return "";
            });

            ConsoleCommands.RegisterCommand("echo", "echo <text>", "Print text to terminal", args => string.Join(" ", args));

            ConsoleCommands.RegisterCommand("term_info", "term_info", "Show active terminal font chain, locale, and IME state", _ =>
            {
                EnsureFontOnly();
                var locale = GetCurrentLocaleCode();
                return $"FontChain: {_activeFontSummary}\nFontSize : {_cachedFontSize}px\nLocale   : {locale}\nIME Mode : {Input.imeCompositionMode}\nOpen     : {_isOpen}";
            });

            ConsoleCommands.RegisterCommand("term_open", "term_open", "Open the modern terminal window", _ =>
            {
                Open();
                return "Modern terminal opened.";
            });

            ConsoleCommands.RegisterCommand("history", "history [count|clear]", "Show or clear command history", args =>
            {
                if (args.Length > 0 && args[0].Equals("clear", StringComparison.OrdinalIgnoreCase))
                {
                    _history.Clear();
                    return T("msg_history_cleared", "Command history cleared.");
                }
                int n = args.Length > 0 && int.TryParse(args[0], out var parsed) ? Mathf.Clamp(parsed, 1, 200) : 30;
                var entries = _history.Entries;
                int start = Math.Max(0, entries.Count - n);
                var sb = new StringBuilder();
                for (int i = start; i < entries.Count; i++)
                {
                    sb.AppendLine($"  {i + 1,4}: {entries[i]}");
                }
                return sb.Length > 0 ? sb.ToString().TrimEnd() : T("msg_history_empty", "(history is empty)");
            });

            ConsoleCommands.RegisterCommand("copy", "copy <command...>", "Run a command and copy its output to clipboard", args =>
            {
                if (args.Length == 0) return "Usage: copy <command...>";
                var subCmd = string.Join(" ", args);
                var lines = ConsoleCommands.Execute(subCmd);
                var joined = string.Join(Environment.NewLine, lines);
                GUIUtility.systemCopyBuffer = joined;
                ShowToast(T("toast_copied_chars", "Copied {0} chars").Replace("{0}", joined.Length.ToString()));
                return joined + $"\n[Copied {joined.Length} chars to clipboard]";
            }, (args, idx) => idx == 0
                ? ConsoleCommands.GetAllCommands().Select(c => new CompletionItem(c.Name, c.Description))
                : Array.Empty<CompletionItem>());

            ConsoleCommands.RegisterCommand("alias", "alias [name=command | remove <name>]", "Manage persistent command aliases", args =>
            {
                if (args.Length == 0)
                {
                    if (_aliases.Count == 0) return "No aliases defined. Example: alias gb=battle GrassGuy";
                    return string.Join("\n", _aliases.OrderBy(kv => kv.Key).Select(kv => $"  {kv.Key} = {kv.Value}"));
                }

                if (args[0].Equals("remove", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
                {
                    if (_aliases.Remove(args[1]))
                    {
                        SaveAliases();
                        return $"Removed alias '{args[1]}'.";
                    }
                    return $"Alias '{args[1]}' not found.";
                }

                var joined = string.Join(" ", args);
                int eq = joined.IndexOf('=');
                if (eq <= 0 || eq >= joined.Length - 1)
                {
                    return "Usage: alias <name>=<command>  OR  alias remove <name>";
                }

                var key = joined.Substring(0, eq).Trim();
                var val = joined.Substring(eq + 1).Trim();
                _aliases[key] = val;
                SaveAliases();
                return $"Defined alias: {key} = {val}";
            });
        }

        private void Update()
        {
            var hotkey = ModTheDicePlugin.LoaderConfig != null
                ? ModTheDicePlugin.LoaderConfig.ConsoleHotkey.Value
                : KeyCode.F9;

            if (Input.GetKeyDown(hotkey))
            {
                Toggle();
                return;
            }

            if (_cfg != null && _cfg.EnableBackquoteHotkey && Input.GetKeyDown(KeyCode.BackQuote))
            {
                if (!_isOpen || GUI.GetNameOfFocusedControl() != InputControlName)
                {
                    Toggle();
                }
            }
        }

        private void OnGUI()
        {
            if (!_isOpen) return;

            EnsureStyles();

            // Keep IME enabled while typing in terminal so CJK input methods work seamlessly
            if (Input.imeCompositionMode != IMECompositionMode.On)
            {
                Input.imeCompositionMode = IMECompositionMode.On;
            }

            _windowRect.width = Mathf.Clamp(_windowRect.width, 560, Screen.width - 20);
            _windowRect.height = Mathf.Clamp(_windowRect.height, 320, Screen.height - 20);
            _windowRect.x = Mathf.Clamp(_windowRect.x, 0, Math.Max(0, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0, Math.Max(0, Screen.height - _windowRect.height));

            _windowRect = GUI.Window(94890, _windowRect, DrawTerminalWindow, "", _windowStyle);
        }

        private void DrawTerminalWindow(int windowId)
        {
            var e = Event.current;
            var focused = GUI.GetNameOfFocusedControl();

            if (e.type == EventType.KeyDown)
            {
                if (HandleKeyDownPreControl(e, focused))
                {
                    e.Use();
                }
            }

            GUILayout.BeginVertical();

            DrawHeaderBar();
            DrawOutputArea();

            if (_autoComplete.IsPopupOpen && !_reverseSearchMode)
            {
                DrawAutocompletePopup();
            }

            if (_reverseSearchMode)
            {
                DrawReverseSearchBar();
            }
            else
            {
                DrawInputBar();
            }

            DrawStatusBar();

            GUILayout.EndVertical();

            HandleResizeGrip();
            GUI.DragWindow(new Rect(0, 0, _windowRect.width - 20, 26));
        }

        private void DrawHeaderBar()
        {
            GUILayout.BeginHorizontal(GUILayout.Height(24));
            GUILayout.Label("  " + T("title", "ModTheDice Terminal"), _promptStyle, GUILayout.Width(210));

            GUILayout.Label(T("lbl_filter", "Filter:"), _toolbarLabelStyle, GUILayout.Width(50));
            var newFilter = GUILayout.TextField(_filterText, _inputStyle, GUILayout.Width(160), GUILayout.Height(20));
            if (newFilter != _filterText)
            {
                _filterText = newFilter;
                RebuildOutputText();
            }

            GUILayout.FlexibleSpace();

            if (GUILayout.Button(T("btn_copy_sel", "Copy Sel"), _buttonStyle, GUILayout.Width(76), GUILayout.Height(20)))
            {
                CopyCurrentSelectionOrAll(fallbackAll: false);
                RequestInputFocus(_input.Length);
            }
            if (GUILayout.Button(T("btn_copy_all", "Copy All"), _buttonStyle, GUILayout.Width(76), GUILayout.Height(20)))
            {
                GUIUtility.systemCopyBuffer = _outputText;
                ShowToast(T("toast_copied_all", "Copied all ({0} chars)").Replace("{0}", _outputText.Length.ToString()));
                RequestInputFocus(_input.Length);
            }
            if (GUILayout.Button(T("btn_clear", "Clear"), _buttonStyle, GUILayout.Width(56), GUILayout.Height(20)))
            {
                ClearOutput();
                RequestInputFocus(_input.Length);
            }
            if (GUILayout.Button("X", _buttonStyle, GUILayout.Width(26), GUILayout.Height(20)))
            {
                Close();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
        }

        private void DrawOutputArea()
        {
            if (_scrollToBottomNextFrame)
            {
                _outputScroll.y = float.MaxValue;
                _scrollToBottomNextFrame = false;
            }

            _outputScroll = GUILayout.BeginScrollView(_outputScroll, false, true, GUILayout.ExpandHeight(true));

            GUI.SetNextControlName(OutputControlName);
            var e = Event.current;
            bool blockEditKey = GUI.GetNameOfFocusedControl() == OutputControlName &&
                                e.type == EventType.KeyDown &&
                                !e.control && !e.command &&
                                e.keyCode != KeyCode.LeftArrow && e.keyCode != KeyCode.RightArrow &&
                                e.keyCode != KeyCode.UpArrow && e.keyCode != KeyCode.DownArrow &&
                                e.keyCode != KeyCode.Home && e.keyCode != KeyCode.End &&
                                e.keyCode != KeyCode.PageUp && e.keyCode != KeyCode.PageDown &&
                                e.keyCode != KeyCode.Escape;

            if (blockEditKey)
            {
                RequestInputFocus(_input.Length);
            }

            // Strictly read-only: ignore returned mutated text while keeping full drag-select & Ctrl+C copy
            GUILayout.TextArea(_outputText, _outputStyle, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            GUILayout.EndScrollView();
        }

        private void DrawAutocompletePopup()
        {
            var candidates = _autoComplete.Candidates;
            int maxVisible = _cfg != null ? Mathf.Clamp(_cfg.MaxSuggestions, 3, 20) : 8;
            int selected = _autoComplete.SelectedIndex;

            int start = 0;
            if (selected >= maxVisible)
            {
                start = selected - maxVisible + 1;
            }
            int end = Math.Min(candidates.Count, start + maxVisible);

            GUILayout.BeginVertical(_popupBoxStyle);
            var header = T("popup_header", "Completions ({0}/{1}) — Tab/Shift+Tab cycle, Enter/Click accept, Esc dismiss")
                .Replace("{0}", Math.Max(1, selected + 1).ToString())
                .Replace("{1}", candidates.Count.ToString());
            GUILayout.Label("  " + header, _hintStyle);

            for (int i = start; i < end; i++)
            {
                var item = candidates[i];
                bool isSel = i == selected;
                var style = isSel ? _popupSelectedStyle : _popupItemStyle;
                var label = string.IsNullOrEmpty(item.Hint)
                    ? $"  {item.Value}"
                    : $"  {item.Value,-32}  {item.Hint}";

                if (GUILayout.Button(label, style))
                {
                    var (nextInput, nextCursor) = _autoComplete.ApplyCandidate(_input, i, appendSpace: true);
                    _input = nextInput;
                    RequestInputFocus(nextCursor);
                }
            }
            GUILayout.EndVertical();
        }

        private void DrawReverseSearchBar()
        {
            GUILayout.BeginHorizontal(GUILayout.Height(28));
            GUILayout.Label($"(reverse-i-search)`{_reverseQuery}':", _promptStyle, GUILayout.ExpandWidth(false));

            GUI.SetNextControlName(ReverseSearchControlName);
            var nextQ = GUILayout.TextField(_reverseQuery, _inputStyle, GUILayout.Width(200), GUILayout.Height(24));
            if (nextQ != _reverseQuery)
            {
                _reverseQuery = nextQ;
                _reverseSkip = 0;
                _reverseMatch = _history.ReverseSearch(_reverseQuery, _reverseSkip) ?? "";
            }

            GUILayout.Label(string.IsNullOrEmpty(_reverseMatch) ? "  <no match>" : $"  => {_reverseMatch}", _hintStyle, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            if (_refocusFramesRemaining > 0)
            {
                GUI.FocusControl(ReverseSearchControlName);
                if (Event.current.type == EventType.Repaint) _refocusFramesRemaining--;
            }
        }

        private void DrawInputBar()
        {
            GUILayout.Space(4);
            GUILayout.BeginHorizontal(GUILayout.Height(28));
            GUILayout.Label(" dice>", _promptStyle, GUILayout.Width(58), GUILayout.Height(24));

            GUI.SetNextControlName(InputControlName);
            var inputRect = GUILayoutUtility.GetRect(new GUIContent(_input), _inputStyle, GUILayout.ExpandWidth(true), GUILayout.Height(24));
            var nextInput = GUI.TextField(inputRect, _input, _inputStyle);

            if (nextInput != _input)
            {
                _input = nextInput;
                _history.ResetNavigation();
                var cur = GetCurrentTextEditor()?.cursorIndex ?? _input.Length;
                _autoComplete.RefreshIfOpen(_input, cur);
            }

            // Guarantee focus returns to the input bar across Layout + Repaint frames (after Enter or clicking Run/buttons)
            if (_refocusFramesRemaining > 0)
            {
                GUI.FocusControl(InputControlName);
                if (Event.current.type == EventType.Repaint)
                {
                    _refocusFramesRemaining--;
                }
            }

            if (_pendingCursorPos >= 0 && GUI.GetNameOfFocusedControl() == InputControlName)
            {
                var te = GetCurrentTextEditor();
                if (te != null)
                {
                    int clamped = Mathf.Clamp(_pendingCursorPos, 0, _input.Length);
                    te.cursorIndex = clamped;
                    te.selectIndex = clamped;
                }
                if (Event.current.type == EventType.Repaint)
                {
                    _pendingCursorPos = -1;
                }
            }

            // Inline Fish/Zsh-style ghost suggestion (hide while IME is composing CJK text)
            if (_cfg != null && _cfg.EnableGhostSuggestions && string.IsNullOrEmpty(Input.compositionString) && Event.current.type == EventType.Repaint)
            {
                var te = GUI.GetNameOfFocusedControl() == InputControlName ? GetCurrentTextEditor() : null;
                int cursorPos = te != null ? te.cursorIndex : _input.Length;
                var ghost = _autoComplete.GetGhostSuffix(_input, cursorPos, _history);
                if (!string.IsNullOrEmpty(ghost))
                {
                    var typedSize = _inputStyle.CalcSize(new GUIContent(_input));
                    float ghostX = inputRect.x + typedSize.x - _inputStyle.padding.right;
                    float availW = inputRect.xMax - ghostX - 4f;
                    if (availW > 12f)
                    {
                        var ghostRect = new Rect(ghostX, inputRect.y, availW, inputRect.height);
                        GUI.Label(ghostRect, ghost, _ghostStyle);
                    }
                }
            }

            if (GUILayout.Button(T("btn_run", "Run"), _buttonStyle, GUILayout.Width(58), GUILayout.Height(24)))
            {
                SubmitCurrentInput();
                RequestInputFocus(0);
            }

            GUILayout.EndHorizontal();
        }

        private void DrawStatusBar()
        {
            GUILayout.BeginHorizontal(GUILayout.Height(18));
            string status;
            if (Time.realtimeSinceStartup < _statusToastUntil && !string.IsNullOrEmpty(_statusToast))
            {
                status = _statusToast;
            }
            else
            {
                status = T("status_bar", "History: {0} | Aliases: {1} | Font: {2} | [Ctrl+R] Search | [Tab] Complete | [Ctrl+C] Copy/Cancel")
                    .Replace("{0}", _history.Entries.Count.ToString())
                    .Replace("{1}", _aliases.Count.ToString())
                    .Replace("{2}", _activeFontSummary);
            }
            GUILayout.Label(" " + status, _hintStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label("///", _hintStyle, GUILayout.Width(24));
            GUILayout.EndHorizontal();
        }

        private bool HandleKeyDownPreControl(Event e, string focused)
        {
            bool ctrl = e.control || e.command;
            bool shift = e.shift;

            // Do not hijack Enter/Arrow/Backspace while user is actively selecting candidates in an IME (Chinese/Japanese/Korean)
            if (!string.IsNullOrEmpty(Input.compositionString))
            {
                return false;
            }

            // ---- Reverse-i-search mode (Ctrl+R) ----
            if (_reverseSearchMode)
            {
                if (e.keyCode == KeyCode.Escape)
                {
                    _reverseSearchMode = false;
                    RequestInputFocus(_input.Length);
                    return true;
                }
                if (ctrl && e.keyCode == KeyCode.R)
                {
                    _reverseSkip++;
                    var next = _history.ReverseSearch(_reverseQuery, _reverseSkip);
                    if (next == null)
                    {
                        _reverseSkip = 0;
                        next = _history.ReverseSearch(_reverseQuery, 0) ?? "";
                    }
                    _reverseMatch = next;
                    return true;
                }
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    _reverseSearchMode = false;
                    if (!string.IsNullOrEmpty(_reverseMatch))
                    {
                        _input = _reverseMatch;
                        SubmitCurrentInput();
                    }
                    RequestInputFocus(0);
                    return true;
                }
                if (e.keyCode == KeyCode.RightArrow || e.keyCode == KeyCode.Tab)
                {
                    _reverseSearchMode = false;
                    if (!string.IsNullOrEmpty(_reverseMatch))
                    {
                        _input = _reverseMatch;
                        RequestInputFocus(_input.Length);
                    }
                    else
                    {
                        RequestInputFocus(_input.Length);
                    }
                    return true;
                }
                return false;
            }

            // ---- Global terminal shortcuts ----
            if (ctrl && e.keyCode == KeyCode.L)
            {
                ClearOutput();
                RequestInputFocus(_input.Length);
                return true;
            }

            if (ctrl && e.keyCode == KeyCode.R)
            {
                _reverseSearchMode = true;
                _reverseQuery = "";
                _reverseSkip = 0;
                _reverseMatch = _history.ReverseSearch("", 0) ?? "";
                _autoComplete.Reset();
                RequestInputFocus();
                return true;
            }

            if (e.keyCode == KeyCode.Escape)
            {
                if (_autoComplete.IsPopupOpen)
                {
                    _autoComplete.Reset();
                    RequestInputFocus(_input.Length);
                    return true;
                }
                Close();
                return true;
            }

            if (ctrl && e.keyCode == KeyCode.C)
            {
                var te = GetCurrentTextEditor();
                if (te != null && te.hasSelection)
                {
                    te.Copy();
                    ShowToast(T("toast_copied_chars", "Copied {0} chars").Replace("{0}", te.SelectedText.Length.ToString()));
                    return true;
                }

                if (focused == InputControlName && !string.IsNullOrEmpty(_input))
                {
                    AppendOutput($"> {_input}^C");
                    _input = "";
                    _history.ResetNavigation();
                    _autoComplete.Reset();
                    RequestInputFocus(0);
                    return true;
                }

                return false;
            }

            if (focused == OutputControlName)
            {
                // Allow Enter from output pane to jump straight back into input bar
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    RequestInputFocus(_input.Length);
                    return true;
                }
                return false;
            }

            var editor = GetCurrentTextEditor();
            int cursor = editor != null ? Mathf.Clamp(editor.cursorIndex, 0, _input.Length) : _input.Length;

            // Enter -> auto-execute command and keep focus inside the input bar
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            {
                if (_autoComplete.IsPopupOpen && _autoComplete.SelectedIndex >= 0)
                {
                    var (applied, _) = _autoComplete.ApplyCandidate(_input, _autoComplete.SelectedIndex, appendSpace: false);
                    _input = applied;
                }
                SubmitCurrentInput();
                RequestInputFocus(0);
                return true;
            }

            if (e.keyCode == KeyCode.Tab)
            {
                var (nextInput, nextCursor) = _autoComplete.HandleTab(_input, cursor, shift);
                _input = nextInput;
                RequestInputFocus(nextCursor);
                return true;
            }

            if (!ctrl && !shift && e.keyCode == KeyCode.RightArrow && cursor == _input.Length && _cfg != null && _cfg.EnableGhostSuggestions)
            {
                var ghost = _autoComplete.GetGhostSuffix(_input, cursor, _history);
                if (!string.IsNullOrEmpty(ghost))
                {
                    _input += ghost;
                    _autoComplete.Reset();
                    RequestInputFocus(_input.Length);
                    return true;
                }
            }

            if (e.keyCode == KeyCode.UpArrow)
            {
                if (_autoComplete.IsPopupOpen)
                {
                    _autoComplete.MoveSelection(-1);
                    return true;
                }
                var prev = _history.NavigateUp(_input);
                if (prev != null)
                {
                    _input = prev;
                    RequestInputFocus(_input.Length);
                }
                return true;
            }

            if (e.keyCode == KeyCode.DownArrow)
            {
                if (_autoComplete.IsPopupOpen)
                {
                    _autoComplete.MoveSelection(+1);
                    return true;
                }
                var next = _history.NavigateDown();
                if (next != null)
                {
                    _input = next;
                    RequestInputFocus(_input.Length);
                }
                return true;
            }

            if (ctrl && e.keyCode == KeyCode.A)
            {
                RequestInputFocus(0);
                return true;
            }
            if (ctrl && e.keyCode == KeyCode.E)
            {
                RequestInputFocus(_input.Length);
                return true;
            }
            if (ctrl && e.keyCode == KeyCode.U)
            {
                _input = cursor < _input.Length ? _input.Substring(cursor) : "";
                _autoComplete.Reset();
                RequestInputFocus(0);
                return true;
            }
            if (ctrl && e.keyCode == KeyCode.K)
            {
                _input = _input.Substring(0, cursor);
                _autoComplete.Reset();
                RequestInputFocus(cursor);
                return true;
            }
            if (ctrl && (e.keyCode == KeyCode.W || e.keyCode == KeyCode.Backspace))
            {
                int prevWord = FindPreviousWordBoundary(_input, cursor);
                _input = _input.Remove(prevWord, cursor - prevWord);
                _autoComplete.Reset();
                RequestInputFocus(prevWord);
                return true;
            }
            if (ctrl && e.keyCode == KeyCode.LeftArrow)
            {
                RequestInputFocus(FindPreviousWordBoundary(_input, cursor));
                return true;
            }
            if (ctrl && e.keyCode == KeyCode.RightArrow)
            {
                RequestInputFocus(FindNextWordBoundary(_input, cursor));
                return true;
            }
            if (ctrl && e.keyCode == KeyCode.V)
            {
                var clip = (GUIUtility.systemCopyBuffer ?? "").Replace("\r\n", "; ").Replace("\n", "; ").Trim();
                if (!string.IsNullOrEmpty(clip))
                {
                    _input = _input.Insert(cursor, clip);
                    _autoComplete.Reset();
                    RequestInputFocus(cursor + clip.Length);
                }
                return true;
            }

            return false;
        }

        private void SubmitCurrentInput()
        {
            var raw = (_input ?? "").Trim();
            _input = "";
            _autoComplete.Reset();

            if (string.IsNullOrEmpty(raw))
            {
                RequestInputFocus(0);
                return;
            }

            _history.Add(raw);
            AppendOutput($"> {raw}");

            var expanded = ExpandAlias(raw);
            var results = ConsoleCommands.Execute(expanded);
            foreach (var line in results)
            {
                AppendOutput(line);
            }

            _scrollToBottomNextFrame = true;
            RequestInputFocus(0);
        }

        private string ExpandAlias(string raw)
        {
            var tokens = ConsoleCommands.Tokenize(raw);
            if (tokens.Count == 0) return raw;
            if (_aliases.TryGetValue(tokens[0], out var target))
            {
                var rest = raw.Length > tokens[0].Length ? raw.Substring(tokens[0].Length) : "";
                return target + rest;
            }
            return raw;
        }

        public void AppendOutput(string text)
        {
            if (text == null) return;
            foreach (var line in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                _lines.Add(line);
            }
            while (_lines.Count > MaxOutputLines)
            {
                _lines.RemoveAt(0);
            }
            RebuildOutputText();
            _scrollToBottomNextFrame = true;
        }

        private void ClearOutput()
        {
            _lines.Clear();
            _outputText = "";
        }

        private void RebuildOutputText()
        {
            if (string.IsNullOrWhiteSpace(_filterText))
            {
                _outputText = string.Join("\n", _lines);
            }
            else
            {
                var f = _filterText.Trim();
                _outputText = string.Join("\n", _lines.Where(l => l.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0));
            }
        }

        private void CopyCurrentSelectionOrAll(bool fallbackAll)
        {
            var te = GetCurrentTextEditor();
            if (te != null && te.hasSelection)
            {
                te.Copy();
                ShowToast(T("toast_copied_sel", "Copied selection ({0} chars)").Replace("{0}", te.SelectedText.Length.ToString()));
            }
            else if (fallbackAll)
            {
                GUIUtility.systemCopyBuffer = _outputText;
                ShowToast(T("toast_copied_all", "Copied all ({0} chars)").Replace("{0}", _outputText.Length.ToString()));
            }
            else
            {
                ShowToast(T("toast_no_selection", "No text selected — drag mouse in output pane first."));
            }
        }

        private void ShowToast(string msg)
        {
            _statusToast = msg;
            _statusToastUntil = Time.realtimeSinceStartup + 3.0f;
        }

        private static TextEditor? GetCurrentTextEditor()
        {
            if (GUIUtility.keyboardControl == 0) return null;
            return GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl) as TextEditor;
        }

        private static int FindPreviousWordBoundary(string text, int cursor)
        {
            int p = Mathf.Clamp(cursor, 0, text.Length);
            while (p > 0 && char.IsWhiteSpace(text[p - 1])) p--;
            while (p > 0 && !char.IsWhiteSpace(text[p - 1])) p--;
            return p;
        }

        private static int FindNextWordBoundary(string text, int cursor)
        {
            int p = Mathf.Clamp(cursor, 0, text.Length);
            while (p < text.Length && !char.IsWhiteSpace(text[p])) p++;
            while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
            return p;
        }

        private void HandleResizeGrip()
        {
            var gripRect = new Rect(_windowRect.width - 20, _windowRect.height - 20, 20, 20);
            var e = Event.current;
            if (e.type == EventType.MouseDown && gripRect.Contains(e.mousePosition))
            {
                _isResizing = true;
                _resizeStartMouse = GUIUtility.GUIToScreenPoint(e.mousePosition);
                _resizeStartSize = new Vector2(_windowRect.width, _windowRect.height);
                e.Use();
            }
            else if (_isResizing && e.type == EventType.MouseDrag)
            {
                var cur = GUIUtility.GUIToScreenPoint(e.mousePosition);
                var delta = cur - _resizeStartMouse;
                _windowRect.width = Mathf.Max(560, _resizeStartSize.x + delta.x);
                _windowRect.height = Mathf.Max(320, _resizeStartSize.y + delta.y);
                e.Use();
            }
            else if (_isResizing && e.type == EventType.MouseUp)
            {
                _isResizing = false;
                e.Use();
            }
        }

        private void LoadAliases()
        {
            try
            {
                if (!File.Exists(_aliasFilePath)) return;
                var loaded = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(_aliasFilePath));
                if (loaded != null)
                {
                    foreach (var kv in loaded) _aliases[kv.Key] = kv.Value;
                }
            }
            catch (Exception ex) { ModLog.Debug($"Failed loading aliases: {ex.Message}", "ModernConsole"); }
        }

        private void SaveAliases()
        {
            try
            {
                var dir = Path.GetDirectoryName(_aliasFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir!);
                File.WriteAllText(_aliasFilePath, JsonConvert.SerializeObject(_aliases, Formatting.Indented));
            }
            catch (Exception ex) { ModLog.Debug($"Failed saving aliases: {ex.Message}", "ModernConsole"); }
        }

        private void LoadUiLocalizationFiles(string locRoot)
        {
            _uiStrings.Clear();
            if (string.IsNullOrWhiteSpace(locRoot) || !Directory.Exists(locRoot)) return;

            foreach (var dir in Directory.GetDirectories(locRoot))
            {
                var code = Path.GetFileName(dir);
                var uiFile = Path.Combine(dir, "TerminalUI.json");
                if (!File.Exists(uiFile)) continue;
                try
                {
                    var dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(uiFile));
                    if (dict != null) _uiStrings[code] = dict;
                }
                catch (Exception ex)
                {
                    ModLog.Debug($"Failed loading TerminalUI.json for '{code}': {ex.Message}", "ModernConsole");
                }
            }
        }

        private string GetCurrentLocaleCode()
        {
            try
            {
                var code = LocalizationSettings.SelectedLocale?.Identifier.Code;
                if (!string.IsNullOrWhiteSpace(code)) return code!;
            }
            catch { }
            return "en";
        }

        private string T(string key, string fallback)
        {
            var code = GetCurrentLocaleCode();
            if (_uiStrings.TryGetValue(code, out var exact) && exact.TryGetValue(key, out var val)) return val;

            // Prefix match (e.g. zh-CN -> zh-Hans, ja-JP -> ja)
            if (code.StartsWith("zh", StringComparison.OrdinalIgnoreCase) &&
                _uiStrings.TryGetValue("zh-Hans", out var zh) && zh.TryGetValue(key, out var zhVal))
                return zhVal;

            if (_uiStrings.TryGetValue("en", out var en) && en.TryGetValue(key, out var enVal)) return enVal;
            return fallback;
        }

        private Font? BuildMonospaceCrossLanguageFont(string preferred, int fontSize)
        {
            try
            {
                var installed = new HashSet<string>(Font.GetOSInstalledFontNames() ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                var chain = new List<string>();

                void TryAdd(string name)
                {
                    if (string.IsNullOrWhiteSpace(name)) return;
                    if (installed.Count == 0 || installed.Contains(name))
                    {
                        if (!chain.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)))
                            chain.Add(name);
                    }
                }

                // 1. User-selected primary monospace font first
                if (!string.IsNullOrWhiteSpace(preferred) && !preferred.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                {
                    TryAdd(preferred);
                }

                // 2. Priority monospace fonts
                foreach (var f in DefaultMonospacePriority) TryAdd(f);

                // 3. Cross-language CJK / Unicode glyph fallback fonts (zh / ja / ko / symbols)
                foreach (var f in CrossLanguageFallbackFonts) TryAdd(f);

                if (chain.Count == 0)
                {
                    _activeFontSummary = "Unity Default";
                    return null;
                }

                var font = Font.CreateDynamicFontFromOSFont(chain.ToArray(), fontSize);
                if (font != null)
                {
                    font.hideFlags = HideFlags.HideAndDontSave;
                    _activeFontSummary = chain.Count > 1 ? $"{chain[0]} (+{chain.Count - 1} CJK)" : chain[0];
                    return font;
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn($"Failed building OS monospace font chain: {ex.Message}", "ModernConsole");
            }

            _activeFontSummary = "Unity Default";
            return null;
        }

        private void EnsureFontOnly()
        {
            int fontSize = _cfg != null ? Mathf.Clamp(_cfg.FontSize, 11, 24) : 14;
            string prefFont = _cfg != null ? (_cfg.PreferredFont ?? "Auto") : "Auto";
            if (_monoFont != null && _cachedFontSize == fontSize && string.Equals(_cachedPreferredFont, prefFont, StringComparison.OrdinalIgnoreCase))
                return;
            _cachedFontSize = fontSize;
            _cachedPreferredFont = prefFont;
            _monoFont = BuildMonospaceCrossLanguageFont(prefFont, fontSize);
            _stylesReady = false;
        }

        private void EnsureStyles()
        {
            int fontSize = _cfg != null ? Mathf.Clamp(_cfg.FontSize, 11, 24) : 14;
            float alpha = _cfg != null ? Mathf.Clamp(_cfg.BackgroundOpacity, 0.55f, 1.0f) : 0.94f;
            string prefFont = _cfg != null ? (_cfg.PreferredFont ?? "Auto") : "Auto";

            if (_stylesReady &&
                _cachedFontSize == fontSize &&
                Mathf.Abs(_cachedOpacity - alpha) < 0.01f &&
                string.Equals(_cachedPreferredFont, prefFont, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_monoFont == null || _cachedFontSize != fontSize || !string.Equals(_cachedPreferredFont, prefFont, StringComparison.OrdinalIgnoreCase))
            {
                _monoFont = BuildMonospaceCrossLanguageFont(prefFont, fontSize);
            }

            _cachedFontSize = fontSize;
            _cachedOpacity = alpha;
            _cachedPreferredFont = prefFont;
            _stylesReady = true;

            _bgTex = MakeTex(new Color(0.08f, 0.09f, 0.12f, alpha));
            _panelTex = MakeTex(new Color(0.06f, 0.07f, 0.10f, alpha));
            _inputTex = MakeTex(new Color(0.13f, 0.15f, 0.20f, 0.98f));
            _popupTex = MakeTex(new Color(0.11f, 0.13f, 0.18f, 0.98f));
            _selectedTex = MakeTex(new Color(0.22f, 0.36f, 0.58f, 0.98f));

            _windowStyle = new GUIStyle(GUI.skin.box)
            {
                font = _monoFont,
                padding = new RectOffset(8, 8, 6, 6)
            };
            _windowStyle.normal.background = _bgTex;

            _outputStyle = new GUIStyle(GUI.skin.textArea)
            {
                font = _monoFont,
                fontSize = fontSize,
                wordWrap = true,
                richText = false,
                padding = new RectOffset(6, 6, 4, 4)
            };
            _outputStyle.normal.background = _panelTex;
            _outputStyle.focused.background = _panelTex;
            _outputStyle.normal.textColor = new Color(0.86f, 0.89f, 0.95f, 1f);
            _outputStyle.focused.textColor = new Color(0.86f, 0.89f, 0.95f, 1f);

            _inputStyle = new GUIStyle(GUI.skin.textField)
            {
                font = _monoFont,
                fontSize = fontSize,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(6, 6, 2, 2)
            };
            _inputStyle.normal.background = _inputTex;
            _inputStyle.focused.background = _inputTex;
            _inputStyle.normal.textColor = Color.white;
            _inputStyle.focused.textColor = Color.white;

            _ghostStyle = new GUIStyle(_inputStyle)
            {
                font = _monoFont,
                normal = { background = null, textColor = new Color(0.55f, 0.60f, 0.72f, 0.65f) }
            };

            _promptStyle = new GUIStyle(GUI.skin.label)
            {
                font = _monoFont,
                fontSize = fontSize,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            _promptStyle.normal.textColor = new Color(0.45f, 0.78f, 0.98f, 1f);

            _toolbarLabelStyle = new GUIStyle(GUI.skin.label)
            {
                font = _monoFont,
                fontSize = Math.Max(11, fontSize - 2),
                alignment = TextAnchor.MiddleLeft
            };
            _toolbarLabelStyle.normal.textColor = new Color(0.72f, 0.76f, 0.84f, 1f);

            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                font = _monoFont,
                fontSize = Math.Max(11, fontSize - 2),
                alignment = TextAnchor.MiddleCenter
            };

            _popupBoxStyle = new GUIStyle(GUI.skin.box)
            {
                font = _monoFont,
                padding = new RectOffset(4, 4, 4, 4)
            };
            _popupBoxStyle.normal.background = _popupTex;

            _popupItemStyle = new GUIStyle(GUI.skin.label)
            {
                font = _monoFont,
                fontSize = Math.Max(11, fontSize - 1),
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(4, 4, 2, 2)
            };
            _popupItemStyle.normal.textColor = new Color(0.82f, 0.86f, 0.92f, 1f);
            _popupItemStyle.hover.background = _selectedTex;
            _popupItemStyle.hover.textColor = Color.white;

            _popupSelectedStyle = new GUIStyle(_popupItemStyle);
            _popupSelectedStyle.normal.background = _selectedTex;
            _popupSelectedStyle.normal.textColor = Color.white;

            _hintStyle = new GUIStyle(GUI.skin.label)
            {
                font = _monoFont,
                fontSize = Math.Max(10, fontSize - 2),
                alignment = TextAnchor.MiddleLeft
            };
            _hintStyle.normal.textColor = new Color(0.58f, 0.63f, 0.74f, 1f);
        }

        private static Texture2D MakeTex(Color col)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, col);
            tex.Apply();
            tex.hideFlags = HideFlags.HideAndDontSave;
            return tex;
        }
    }
}
