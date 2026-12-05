using System.Globalization;
using System.Text;

namespace Kopche.Core.State;

/// <summary>Marker value: the source behind a state key is not reachable (no headset, OBS closed…).</summary>
public sealed class Unavailable
{
    public static readonly Unavailable Value = new();
    private Unavailable() { }
    public override string ToString() => "unavailable";
}

/// <summary>A state key, optionally with an argument: <c>audio.mic.muted</c>, <c>app.running('obs64.exe')</c>.</summary>
public readonly record struct StateRef(string Name, string? Arg = null)
{
    public string Root => Name.Split('.')[0];
    public override string ToString() => Arg == null ? Name : $"{Name}('{Arg.Replace("'", "\\'")}')";
}

public sealed class ExprException(string message, int position) : Exception($"{message} (at {position + 1})")
{
    public int Position { get; } = position;
}

/// <summary>
/// The state expression language (docs/recipes.md §3): side-effect free, evaluated by the agent whenever an
/// input changes. Values are bool, double, string, null or <see cref="Unavailable"/>. If any state ref is
/// unavailable, the whole expression is unavailable.
/// </summary>
public abstract record Expr
{
    public static Expr Parse(string text) => new Parser(text).ParseAll();

    /// <summary>All state refs this expression reads (to validate config and know its inputs).</summary>
    public IEnumerable<StateRef> Refs()
    {
        var list = new List<StateRef>();
        Collect(list);
        return list.Distinct();
    }

    protected abstract void Collect(List<StateRef> refs);

    /// <summary>Evaluates with state reads from <paramref name="read"/> and variables from <paramref name="vars"/>.</summary>
    public object? Evaluate(Func<StateRef, object?> read, Func<string, object?>? vars = null)
    {
        var ctx = new Ctx(read, vars ?? (_ => null));
        var result = Eval(ctx);
        return ctx.Unavailable ? Unavailable.Value : result;
    }

    internal abstract object? Eval(Ctx ctx);

    internal sealed class Ctx(Func<StateRef, object?> read, Func<string, object?> vars)
    {
        public bool Unavailable;
        public object? Read(StateRef r)
        {
            var v = read(r);
            if (v is Unavailable) { Unavailable = true; return null; }
            return Normalize(v);
        }
        public object? Var(string name) => Normalize(vars(name));
    }

    /// <summary>Numbers are compared as doubles; everything else stays as it is.</summary>
    internal static object? Normalize(object? v) => v switch
    {
        int i => (double)i,
        long l => (double)l,
        float f => (double)f,
        decimal d => (double)d,
        _ => v,
    };

    public static bool Truthy(object? v) => v switch
    {
        bool b => b,
        double d => d != 0,
        string s => s.Length > 0,
        _ => false,
    };

    // ---------- nodes ----------

    internal sealed record Literal(object? Value) : Expr
    {
        protected override void Collect(List<StateRef> refs) { }
        internal override object? Eval(Ctx ctx) => Value;
    }

    internal sealed record Ref(StateRef StateRef) : Expr
    {
        protected override void Collect(List<StateRef> refs) => refs.Add(StateRef);
        internal override object? Eval(Ctx ctx) => ctx.Read(StateRef);
    }

    internal sealed record Var(string Name) : Expr
    {
        protected override void Collect(List<StateRef> refs) { }
        internal override object? Eval(Ctx ctx) => ctx.Var(Name);
    }

    internal sealed record Not(Expr Inner) : Expr
    {
        protected override void Collect(List<StateRef> refs) => Inner.Collect(refs);
        internal override object? Eval(Ctx ctx) => !Truthy(Inner.Eval(ctx));
    }

    internal sealed record Binary(string Op, Expr Left, Expr Right) : Expr
    {
        protected override void Collect(List<StateRef> refs) { Left.Collect(refs); Right.Collect(refs); }

        internal override object? Eval(Ctx ctx)
        {
            // No short-circuit: every input is read so "unavailable" propagates the same way every time.
            var l = Left.Eval(ctx);
            var r = Right.Eval(ctx);
            return Op switch
            {
                "&&" => Truthy(l) && Truthy(r),
                "||" => Truthy(l) || Truthy(r),
                "==" => Equal(l, r),
                "!=" => !Equal(l, r),
                _ => l is double a && r is double b && Op switch
                {
                    "<" => a < b, "<=" => a <= b, ">" => a > b, ">=" => a >= b, _ => false,
                },
            };
        }

        private static bool Equal(object? a, object? b) => a switch
        {
            null => b == null,
            string s => b is string t && string.Equals(s, t, StringComparison.Ordinal),
            _ => a.Equals(b),
        };
    }

    // ---------- parser ----------

    private sealed class Parser(string text)
    {
        private int _pos;

        public Expr ParseAll()
        {
            var e = Or();
            Skip();
            if (_pos < text.Length) throw new ExprException($"unexpected '{text[_pos]}'", _pos);
            return e;
        }

        private Expr Or()
        {
            var left = And();
            while (Accept("||")) left = new Binary("||", left, And());
            return left;
        }

        private Expr And()
        {
            var left = NotExpr();
            while (Accept("&&")) left = new Binary("&&", left, NotExpr());
            return left;
        }

        private Expr NotExpr()
        {
            Skip();
            if (Peek('!') && !PeekAt(1, '=')) { _pos++; return new Not(NotExpr()); }
            return Cmp();
        }

        private Expr Cmp()
        {
            var left = Value();
            foreach (var op in new[] { "==", "!=", "<=", ">=", "<", ">" })
                if (Accept(op)) return new Binary(op, left, Value());
            return left;
        }

        private Expr Value()
        {
            Skip();
            if (_pos >= text.Length) throw new ExprException("expression ends too early", _pos);
            var c = text[_pos];
            if (c == '(')
            {
                _pos++;
                var e = Or();
                Expect(")");
                return e;
            }
            if (c == '\'') return new Literal(String());
            if (char.IsDigit(c) || (c == '-' && _pos + 1 < text.Length && char.IsDigit(text[_pos + 1]))) return new Literal(Number());
            if (c == '$')
            {
                _pos++;
                return new Var(Name(allowDots: false));
            }
            if (IsNameStart(c))
            {
                var start = _pos;
                var name = Name(allowDots: true);
                switch (name)
                {
                    case "true": return new Literal(true);
                    case "false": return new Literal(false);
                    case "null": return new Literal(null);
                }
                Skip();
                string? arg = null;
                if (Peek('('))
                {
                    _pos++;
                    Skip();
                    if (!Peek('\'')) throw new ExprException("argument must be a 'quoted string'", _pos);
                    arg = String();
                    Expect(")");
                }
                if (!name.Contains('.')) throw new ExprException($"'{name}' is not a state key (expected e.g. audio.mic.muted)", start);
                return new Ref(new StateRef(name, arg));
            }
            throw new ExprException($"unexpected '{c}'", _pos);
        }

        private string Name(bool allowDots)
        {
            var start = _pos;
            if (_pos >= text.Length || !IsNameStart(text[_pos])) throw new ExprException("name expected", _pos);
            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] is '_' or '-' || (allowDots && text[_pos] == '.')))
                _pos++;
            var name = text[start.._pos];
            if (name.EndsWith('.') || name.Contains("..")) throw new ExprException($"bad name '{name}'", start);
            return name;
        }

        private string String()
        {
            var start = _pos;
            _pos++; // opening quote
            var sb = new StringBuilder();
            while (_pos < text.Length && text[_pos] != '\'')
            {
                if (text[_pos] == '\\' && _pos + 1 < text.Length) _pos++;
                sb.Append(text[_pos++]);
            }
            if (_pos >= text.Length) throw new ExprException("string is not closed", start);
            _pos++;
            return sb.ToString();
        }

        private double Number()
        {
            var start = _pos;
            if (text[_pos] == '-') _pos++;
            while (_pos < text.Length && (char.IsDigit(text[_pos]) || text[_pos] == '.')) _pos++;
            if (!double.TryParse(text[start.._pos], NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                throw new ExprException($"bad number '{text[start.._pos]}'", start);
            return d;
        }

        private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

        private void Skip() { while (_pos < text.Length && char.IsWhiteSpace(text[_pos])) _pos++; }
        private bool Peek(char c) => _pos < text.Length && text[_pos] == c;
        private bool PeekAt(int offset, char c) => _pos + offset < text.Length && text[_pos + offset] == c;

        private bool Accept(string token)
        {
            Skip();
            if (string.CompareOrdinal(text, _pos, token, 0, token.Length) != 0) return false;
            // "<" must not eat the first char of "<=" (handled by order), and "!" must not match "!=".
            _pos += token.Length;
            return true;
        }

        private void Expect(string token)
        {
            if (!Accept(token)) throw new ExprException($"'{token}' expected", _pos);
        }
    }
}
