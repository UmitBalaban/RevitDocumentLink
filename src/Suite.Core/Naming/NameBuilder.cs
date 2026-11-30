namespace DocumentLink.Core.Naming;

public enum TokenKind { Field, Text, Counter }

/// <summary>One part of a built name (docs/suite/50 cl. 3).</summary>
public sealed class NameToken
{
    public TokenKind Kind { get; set; }
    /// <summary>Field name (Kind = Field) or literal text / separator (Kind = Text).</summary>
    public string Value { get; set; } = "";
    public int Start { get; set; } = 1;
    public int Step { get; set; } = 1;
    /// <summary>Zero-padded width of the counter (0 = no padding).</summary>
    public int Digits { get; set; } = 2;

    public override string ToString() => Kind switch
    {
        TokenKind.Field => $"[{Value}]",
        TokenKind.Counter => $"#{Start}+{Step} ({Digits} digits)",
        _ => $"\"{Value}\"",
    };
}

/// <summary>An ordered list of tokens. Fields are read through a callback, so the same recipe works for views, sheets and families.</summary>
public sealed class NameRecipe
{
    public List<NameToken> Tokens { get; set; } = new();

    /// <summary>Builds the name of the <paramref name="index"/>-th row (0-based, in the order rows are shown).</summary>
    public string Build(Func<string, string?> field, int index)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var t in Tokens)
        {
            switch (t.Kind)
            {
                case TokenKind.Field: sb.Append(field(t.Value) ?? ""); break;
                case TokenKind.Text: sb.Append(t.Value); break;
                case TokenKind.Counter:
                    var n = t.Start + index * t.Step;
                    sb.Append(t.Digits > 0 ? n.ToString().PadLeft(t.Digits, '0') : n.ToString());
                    break;
            }
        }
        return sb.ToString().Trim();
    }

    public override string ToString() => string.Join(" ", Tokens);
}
