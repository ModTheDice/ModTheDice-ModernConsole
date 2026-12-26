using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModTheDice.Logging;

namespace ModernConsole
{
    /// <summary>
    /// Persistent command history supporting Fish/PSReadLine prefix-aware Up/Down navigation
    /// and Bash/Zsh Ctrl+R reverse incremental search.
    /// </summary>
    public sealed class TerminalHistory
    {
        private readonly List<string> _entries = new List<string>();
        private readonly string _filePath;
        private readonly int _maxEntries;
        private readonly bool _persist;

        private int _navIndex = -1;
        private string _draftBeforeNav = "";
        private string _prefixFilter = "";

        public IReadOnlyList<string> Entries => _entries;

        public TerminalHistory(string filePath, int maxEntries, bool persist)
        {
            _filePath = filePath;
            _maxEntries = Math.Max(20, maxEntries);
            _persist = persist;
            if (_persist) Load();
        }

        public void Add(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return;
            var trimmed = command.Trim();
            if (_entries.Count == 0 || !string.Equals(_entries[_entries.Count - 1], trimmed, StringComparison.Ordinal))
            {
                _entries.Add(trimmed);
                if (_entries.Count > _maxEntries)
                {
                    _entries.RemoveAt(0);
                }
                if (_persist) Save();
            }
            ResetNavigation();
        }

        public void ResetNavigation()
        {
            _navIndex = -1;
            _draftBeforeNav = "";
            _prefixFilter = "";
        }

        public string? NavigateUp(string currentInput)
        {
            if (_entries.Count == 0) return null;

            if (_navIndex == -1)
            {
                _draftBeforeNav = currentInput ?? "";
                _prefixFilter = _draftBeforeNav;
                _navIndex = _entries.Count;
            }

            for (int i = _navIndex - 1; i >= 0; i--)
            {
                if (string.IsNullOrEmpty(_prefixFilter) ||
                    _entries[i].StartsWith(_prefixFilter, StringComparison.OrdinalIgnoreCase))
                {
                    _navIndex = i;
                    return _entries[i];
                }
            }

            return null;
        }

        public string? NavigateDown()
        {
            if (_navIndex == -1) return null;

            for (int i = _navIndex + 1; i < _entries.Count; i++)
            {
                if (string.IsNullOrEmpty(_prefixFilter) ||
                    _entries[i].StartsWith(_prefixFilter, StringComparison.OrdinalIgnoreCase))
                {
                    _navIndex = i;
                    return _entries[i];
                }
            }

            var draft = _draftBeforeNav;
            ResetNavigation();
            return draft;
        }

        public string? ReverseSearch(string query, int skipMatches = 0)
        {
            if (_entries.Count == 0) return null;
            int found = 0;
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                if (string.IsNullOrEmpty(query) ||
                    _entries[i].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (found == skipMatches) return _entries[i];
                    found++;
                }
            }
            return null;
        }

        public void Clear()
        {
            _entries.Clear();
            ResetNavigation();
            if (_persist) Save();
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_filePath)) return;
                foreach (var line in File.ReadAllLines(_filePath))
                {
                    var trimmed = line.Trim();
                    if (!string.IsNullOrEmpty(trimmed)) _entries.Add(trimmed);
                }
                if (_entries.Count > _maxEntries)
                {
                    _entries.RemoveRange(0, _entries.Count - _maxEntries);
                }
            }
            catch (Exception ex)
            {
                ModLog.Debug($"Could not load console history: {ex.Message}", "ModernConsole");
            }
        }

        private void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir!);
                File.WriteAllLines(_filePath, _entries);
            }
            catch (Exception ex)
            {
                ModLog.Debug($"Could not save console history: {ex.Message}", "ModernConsole");
            }
        }
    }
}
