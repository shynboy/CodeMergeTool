using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeMergeTool.Services;

/// <summary>The rules that apply inside one folder: its own .gitignore plus those of the folders above it.</summary>
public sealed class GitIgnore
{
    private sealed record Rule(Regex Pattern, bool IsNegated, bool FoldersOnly);

    public static readonly GitIgnore None = new(null, "", []);

    private readonly GitIgnore? _parent;
    private readonly string _folder;
    private readonly List<Rule> _rules;

    private GitIgnore(GitIgnore? parent, string folder, List<Rule> rules)
    { _parent = parent; _folder = folder; _rules = rules; }

    /// <summary>Loads the rules for a scan root, including those between it and the top of its Git repository.</summary>
    public static GitIgnore ForRoot(string rootFolder)
    {
        var folders = new Stack<string>();
        for (var folder = new DirectoryInfo(rootFolder); folder is not null; folder = folder.Parent)
        {
            folders.Push(folder.FullName);
            // A worktree or submodule has a .git file instead of a folder.
            if (Path.Exists(Path.Combine(folder.FullName, ".git")))
                return folders.Aggregate(None, (rules, path) => rules.Enter(path));
        }
        return None.Enter(rootFolder);
    }

    /// <summary>Adds the .gitignore of a folder, when it has one.</summary>
    public GitIgnore Enter(string folder)
    {
        var file = Path.Combine(folder, ".gitignore");
        if (!File.Exists(file)) return this;
        var rules = File.ReadLines(file).Select(Parse).OfType<Rule>().ToList();
        return rules.Count == 0 ? this : new GitIgnore(this, folder, rules);
    }

    /// <summary>The last matching rule decides, and deeper files win over higher ones.</summary>
    public bool IsIgnored(string path, bool isFolder)
    {
        for (var level = this; level is not null; level = level._parent)
        {
            if (level._rules.Count == 0) continue;
            var relative = Path.GetRelativePath(level._folder, path).Replace(Path.DirectorySeparatorChar, '/');
            for (var i = level._rules.Count - 1; i >= 0; i--)
            {
                var rule = level._rules[i];
                if (rule.FoldersOnly && !isFolder) continue;
                if (rule.Pattern.IsMatch(relative)) return !rule.IsNegated;
            }
        }
        return false;
    }

    private static Rule? Parse(string line)
    {
        // Trailing spaces do not count unless the last one is escaped.
        var end = line.Length;
        while (end > 0 && line[end - 1] == ' ' && !(end > 1 && line[end - 2] == '\\')) end--;
        line = line[..end];
        if (line.Length == 0 || line[0] == '#') return null;

        var negated = line[0] == '!';
        if (negated) line = line[1..];
        var foldersOnly = line.EndsWith('/');
        if (foldersOnly) line = line[..^1];
        var anchored = line.Contains('/');
        if (line.StartsWith('/')) line = line[1..];
        if (line.Length == 0) return null;

        try
        {
            var pattern = $"^{(anchored ? "" : "(?:.*/)?")}{ToRegex(line)}$";
            // Windows file systems ignore case, and so does Git there.
            var options = RegexOptions.CultureInvariant | RegexOptions.Singleline |
                          (OperatingSystem.IsWindows() ? RegexOptions.IgnoreCase : RegexOptions.None);
            return new Rule(new Regex(pattern, options), negated, foldersOnly);
        }
        catch (ArgumentException) { return null; }
    }

    private static string ToRegex(string glob)
    {
        var regex = new StringBuilder();
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*')
            {
                var stars = i;
                while (i + 1 < glob.Length && glob[i + 1] == '*') i++;
                var startsSegment = stars == 0 || glob[stars - 1] == '/';
                if (i - stars == 1 && startsSegment && i + 1 < glob.Length && glob[i + 1] == '/') { regex.Append("(?:.*/)?"); i++; }
                else if (i - stars == 1 && startsSegment && i + 1 == glob.Length) regex.Append(".+");
                else regex.Append("[^/]*");
            }
            else if (c == '?') regex.Append("[^/]");
            else if (c == '[' && ClassEnd(glob, i) is var close and > 0)
            {
                var body = glob[(i + 1)..close];
                var inverted = body[0] is '!' or '^';
                if (inverted) body = body[1..];
                regex.Append("(?!/)[").Append(inverted ? "^" : "").Append(body.Replace("[", "\\[").Replace("]", "\\]").Replace("^", "\\^")).Append(']');
                i = close;
            }
            else
            {
                if (c == '\\' && i + 1 < glob.Length) c = glob[++i];
                regex.Append(Regex.Escape(c.ToString()));
            }
        }
        return regex.ToString();
    }

    /// <summary>Finds the bracket closing a character class; one right after the opening is part of the class.</summary>
    private static int ClassEnd(string glob, int open)
    {
        var first = open + 1;
        if (first < glob.Length && glob[first] is '!' or '^') first++;
        return first + 1 < glob.Length ? glob.IndexOf(']', first + 1) : -1;
    }
}
