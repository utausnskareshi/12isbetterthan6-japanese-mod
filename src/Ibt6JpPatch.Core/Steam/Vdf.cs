using System.Text;

namespace Ibt6JpPatch.Core.Steam;

/// <summary>A node of Valve's text KeyValues format (libraryfolders.vdf, appmanifest_*.acf).</summary>
public sealed class VdfNode
{
    private readonly Dictionary<string, VdfNode> _children = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<KeyValuePair<string, VdfNode>> _ordered = [];

    public string? Value { get; private set; }

    public IReadOnlyList<KeyValuePair<string, VdfNode>> Children => _ordered;

    public VdfNode? this[string key] => _children.TryGetValue(key, out var n) ? n : null;

    public string? GetString(string key) => this[key]?.Value;

    internal static VdfNode Leaf(string value) => new() { Value = value };

    internal void Add(string key, VdfNode child)
    {
        _ordered.Add(new(key, child));
        _children.TryAdd(key, child);
    }
}

public static class Vdf
{
    public static VdfNode Parse(string text)
    {
        var tokens = Tokenize(text);
        var root = new VdfNode();

        // Iterative on purpose: a damaged or planted file with thousands of nested blocks must not overflow the stack
        // (a stack overflow cannot be caught and would end the patcher before it shows anything).
        var parents = new Stack<VdfNode>();
        var node = root;
        int pos = 0;
        while (pos < tokens.Count)
        {
            var t = tokens[pos++];
            if (t.Kind == TokenKind.Close)
            {
                if (parents.Count > 0)
                {
                    node = parents.Pop();
                }

                continue; // a stray '}' at the top level is ignored
            }

            if (t.Kind != TokenKind.String || pos >= tokens.Count)
            {
                continue; // a '{' without a key, or a key at the very end
            }

            var next = tokens[pos];
            if (next.Kind == TokenKind.Open)
            {
                pos++;
                var child = new VdfNode();
                node.Add(t.Text, child);
                parents.Push(node);
                node = child;
            }
            else if (next.Kind == TokenKind.String)
            {
                pos++;
                node.Add(t.Text, VdfNode.Leaf(next.Text));
            }
        }

        return root;
    }

    public static VdfNode ParseFile(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    private enum TokenKind { String, Open, Close }

    private readonly record struct Token(TokenKind Kind, string Text);

    private static List<Token> Tokenize(string s)
    {
        var list = new List<Token>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '{')
            {
                list.Add(new(TokenKind.Open, "{"));
                i++;
            }
            else if (c == '}')
            {
                list.Add(new(TokenKind.Close, "}"));
                i++;
            }
            else if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        char e = s[i + 1];
                        sb.Append(e switch { 'n' => '\n', 't' => '\t', _ => e });
                        i += 2;
                    }
                    else
                    {
                        sb.Append(s[i]);
                        i++;
                    }
                }

                i++; // closing quote
                list.Add(new(TokenKind.String, sb.ToString()));
            }
            else
            {
                int start = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"'))
                {
                    i++;
                }

                list.Add(new(TokenKind.String, s[start..i]));
            }
        }

        return list;
    }
}
