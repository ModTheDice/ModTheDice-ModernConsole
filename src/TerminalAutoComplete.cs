using System;
using System.Collections.Generic;
using System.Linq;
using ModTheDice.UI;

namespace ModernConsole
{
    public sealed class CompletionContext
    {
        public string CommandName { get; set; } = "";
        public int ArgIndex { get; set; } = -1; // -1 means completing the command name itself
        public int TokenStartIndex { get; set; }
        public int TokenEndIndex { get; set; }
        public string Prefix { get; set; } = "";
        public List<CompletionItem> Candidates { get; } = new List<CompletionItem>();
    }

    /// <summary>
    /// Contextual shell-style command & argument autocompletion engine supporting:
    /// - Semicolon chained commands (completes the active command segment at cursor)
    /// - Longest Common Prefix (LCP) expansion on first Tab
    /// - Tab / Shift+Tab cycling across candidates
    /// - Inline ghost suggestion text (Fish/Zsh style)
    /// </summary>
    public sealed class TerminalAutoComplete
    {
        private CompletionContext? _active;
        private int _selectedIndex = -1;
        private string _lastSourceInput = "";

        public bool IsPopupOpen => _active != null && _active.Candidates.Count > 0;
        public IReadOnlyList<CompletionItem> Candidates => _active != null ? _active.Candidates : (IReadOnlyList<CompletionItem>)Array.Empty<CompletionItem>();
        public int SelectedIndex => _selectedIndex;

        public void Reset()
        {
            _active = null;
            _selectedIndex = -1;
            _lastSourceInput = "";
        }

        /// <summary>
        /// Computes an inline ghost completion suffix (the remaining characters to append)
        /// when the cursor is at the end of the input line.
        /// </summary>
        public string GetGhostSuffix(string input, int cursorPos, TerminalHistory history)
        {
            if (string.IsNullOrEmpty(input) || cursorPos != input.Length) return "";

            // 1. Prefer most recent history match starting with exact input (Fish/Zsh style)
            for (int i = history.Entries.Count - 1; i >= 0; i--)
            {
                var h = history.Entries[i];
                if (h.Length > input.Length && h.StartsWith(input, StringComparison.OrdinalIgnoreCase))
                {
                    return h.Substring(input.Length);
                }
            }

            // 2. Fallback to command / argument completer top prefix match
            var ctx = BuildContext(input, cursorPos);
            if (ctx.Candidates.Count == 0 || string.IsNullOrEmpty(ctx.Prefix)) return "";

            var first = ctx.Candidates[0].Value;
            if (first.Length > ctx.Prefix.Length && first.StartsWith(ctx.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                return first.Substring(ctx.Prefix.Length);
            }

            return "";
        }

        /// <summary>
        /// Refreshes suggestions live while typing (if popup is already open).
        /// </summary>
        public void RefreshIfOpen(string input, int cursorPos)
        {
            if (!IsPopupOpen) return;
            if (string.Equals(input, _lastSourceInput, StringComparison.Ordinal)) return;

            var ctx = BuildContext(input, cursorPos);
            if (ctx.Candidates.Count == 0)
            {
                Reset();
                return;
            }
            _active = ctx;
            _selectedIndex = 0;
            _lastSourceInput = input;
        }

        /// <summary>
        /// Handles Tab / Shift+Tab. Returns updated (newInput, newCursorPos).
        /// </summary>
        public (string NewInput, int NewCursor) HandleTab(string input, int cursorPos, bool reverse)
        {
            cursorPos = Math.Max(0, Math.Min(cursorPos, input.Length));

            if (_active == null || !string.Equals(input, _lastSourceInput, StringComparison.Ordinal))
            {
                var ctx = BuildContext(input, cursorPos);
                if (ctx.Candidates.Count == 0)
                {
                    Reset();
                    return (input, cursorPos);
                }

                _active = ctx;

                // Single exact match -> complete immediately and append space if command name
                if (ctx.Candidates.Count == 1)
                {
                    var replacement = ctx.Candidates[0].Value;
                    bool appendSpace = ctx.ArgIndex < 0 && ctx.TokenEndIndex == input.Length;
                    var applied = ApplyReplacement(input, ctx, replacement, appendSpace, out int newCursor);
                    Reset();
                    return (applied, newCursor);
                }

                // Multiple matches: expand Longest Common Prefix first if strictly longer than prefix
                var lcp = ComputeLongestCommonPrefix(ctx.Candidates.Select(c => c.Value).ToList());
                if (lcp.Length > ctx.Prefix.Length)
                {
                    var applied = ApplyReplacement(input, ctx, lcp, false, out int newCursor);
                    _active = BuildContext(applied, newCursor);
                    _selectedIndex = 0;
                    _lastSourceInput = applied;
                    return (applied, newCursor);
                }

                _selectedIndex = reverse ? ctx.Candidates.Count - 1 : 0;
                var firstApplied = ApplyReplacement(input, ctx, ctx.Candidates[_selectedIndex].Value, false, out int firstCursor);
                _active.TokenEndIndex = _active.TokenStartIndex + ctx.Candidates[_selectedIndex].Value.Length;
                _lastSourceInput = firstApplied;
                return (firstApplied, firstCursor);
            }

            // Already cycling through active candidates
            int count = _active.Candidates.Count;
            if (count == 0) return (input, cursorPos);

            _selectedIndex = reverse
                ? (_selectedIndex - 1 + count) % count
                : (_selectedIndex + 1) % count;

            var chosen = _active.Candidates[_selectedIndex].Value;
            var cycled = ApplyReplacement(input, _active, chosen, false, out int cycledCursor);
            _active.TokenEndIndex = _active.TokenStartIndex + chosen.Length;
            _lastSourceInput = cycled;
            return (cycled, cycledCursor);
        }

        public (string NewInput, int NewCursor) ApplyCandidate(string input, int candidateIndex, bool appendSpace)
        {
            if (_active == null || candidateIndex < 0 || candidateIndex >= _active.Candidates.Count)
                return (input, input.Length);

            var chosen = _active.Candidates[candidateIndex].Value;
            var res = ApplyReplacement(input, _active, chosen, appendSpace, out int newCursor);
            Reset();
            return (res, newCursor);
        }

        public void MoveSelection(int delta)
        {
            if (_active == null || _active.Candidates.Count == 0) return;
            int count = _active.Candidates.Count;
            _selectedIndex = ((_selectedIndex < 0 ? 0 : _selectedIndex) + delta % count + count) % count;
        }

        private static string ApplyReplacement(string input, CompletionContext ctx, string replacement, bool appendSpace, out int newCursor)
        {
            string before = input.Substring(0, ctx.TokenStartIndex);
            string after = ctx.TokenEndIndex < input.Length ? input.Substring(ctx.TokenEndIndex) : "";
            string insert = replacement + (appendSpace && (after.Length == 0 || !char.IsWhiteSpace(after[0])) ? " " : "");
            newCursor = before.Length + insert.Length;
            return before + insert + after;
        }

        public static CompletionContext BuildContext(string input, int cursorPos)
        {
            cursorPos = Math.Max(0, Math.Min(cursorPos, input.Length));

            // Find active semicolon segment containing cursorPos
            int segStart = 0;
            bool inQuotes = false;
            for (int i = 0; i < cursorPos; i++)
            {
                if (input[i] == '"') inQuotes = !inQuotes;
                else if (input[i] == ';' && !inQuotes) segStart = i + 1;
            }

            // Skip leading spaces in segment
            while (segStart < cursorPos && char.IsWhiteSpace(input[segStart])) segStart++;

            // Find token boundaries inside [segStart..cursorPos]
            var tokenSpans = new List<(int Start, int End, string Text)>();
            int pos = segStart;
            while (pos < cursorPos)
            {
                while (pos < cursorPos && char.IsWhiteSpace(input[pos])) pos++;
                if (pos >= cursorPos) break;
                int tStart = pos;
                bool q = false;
                while (pos < cursorPos && (q || !char.IsWhiteSpace(input[pos])))
                {
                    if (input[pos] == '"') q = !q;
                    pos++;
                }
                tokenSpans.Add((tStart, pos, input.Substring(tStart, pos - tStart).Trim('"')));
            }

            bool endsWithSpace = cursorPos > segStart && char.IsWhiteSpace(input[cursorPos - 1]);

            var ctx = new CompletionContext();
            if (tokenSpans.Count == 0)
            {
                ctx.CommandName = "";
                ctx.ArgIndex = -1;
                ctx.TokenStartIndex = cursorPos;
                ctx.TokenEndIndex = cursorPos;
                ctx.Prefix = "";
            }
            else if (tokenSpans.Count == 1 && !endsWithSpace)
            {
                ctx.CommandName = tokenSpans[0].Text;
                ctx.ArgIndex = -1;
                ctx.TokenStartIndex = tokenSpans[0].Start;
                ctx.TokenEndIndex = FindTokenEndForward(input, cursorPos);
                ctx.Prefix = tokenSpans[0].Text;
            }
            else
            {
                ctx.CommandName = tokenSpans[0].Text;
                if (endsWithSpace)
                {
                    ctx.ArgIndex = tokenSpans.Count - 1;
                    ctx.TokenStartIndex = cursorPos;
                    ctx.TokenEndIndex = cursorPos;
                    ctx.Prefix = "";
                }
                else
                {
                    var last = tokenSpans[tokenSpans.Count - 1];
                    ctx.ArgIndex = tokenSpans.Count - 2;
                    ctx.TokenStartIndex = last.Start;
                    ctx.TokenEndIndex = FindTokenEndForward(input, cursorPos);
                    ctx.Prefix = last.Text;
                }
            }

            var argsSoFar = tokenSpans.Skip(1).Select(t => t.Text).ToArray();
            var candidates = ConsoleCommands.GetCompletions(ctx.CommandName, argsSoFar, ctx.ArgIndex, ctx.Prefix);
            ctx.Candidates.AddRange(candidates);
            return ctx;
        }

        private static int FindTokenEndForward(string input, int cursorPos)
        {
            int p = cursorPos;
            while (p < input.Length && !char.IsWhiteSpace(input[p]) && input[p] != ';') p++;
            return p;
        }

        private static string ComputeLongestCommonPrefix(List<string> values)
        {
            if (values.Count == 0) return "";
            string prefix = values[0];
            for (int i = 1; i < values.Count; i++)
            {
                int len = Math.Min(prefix.Length, values[i].Length);
                int j = 0;
                while (j < len && char.ToLowerInvariant(prefix[j]) == char.ToLowerInvariant(values[i][j])) j++;
                prefix = prefix.Substring(0, j);
                if (prefix.Length == 0) break;
            }
            return prefix;
        }
    }
}
