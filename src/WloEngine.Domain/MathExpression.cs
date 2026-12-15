using System.Globalization;
using System.Text.RegularExpressions;

namespace WloEngine.Domain;

public sealed class MathExpression
{
    private static readonly Dictionary<string, MathExpression> Cache = [];
    private static readonly Dictionary<string, int> Arity = new()
    {
        ["MIN"] = 2, ["MAX"] = 2, ["ABS"] = 1, ["ROUND"] = 1, ["FLOOR"] = 1,
        ["CEIL"] = 1, ["CLAMP"] = 3, ["SQRT"] = 1, ["POW"] = 2, ["IF"] = 3
    };

    public static IEnumerable<string> Functions => Arity.Keys;
    private sealed record Node(string Op, int Position, Node[] Args, decimal? Literal = null);
    private readonly Node root;
    private readonly Dictionary<string, int> variables = [];
    public IEnumerable<string> Variables => variables.Keys;
    public int Position(string name) => variables[name];

    public static string StatVariable(string layer, string code)
    {
        var plain = Regex.IsMatch(code, @"^[\p{L}_][\p{L}\p{Nd}_]*$");
        return plain ? $"{layer}.{code}" : $"{layer}.[{code.Replace("]", "]]")}]";
    }

    public static MathExpression Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2048)
            throw new InvalidDataException("公式長度須為 1 至 2048 字。");
        lock (Cache)
        {
            if (Cache.TryGetValue(text, out var found)) return found;
            var parsed = new MathExpression(text);
            if (Cache.Count >= 256) Cache.Remove(Cache.Keys.First());
            return Cache[text] = parsed;
        }
    }

    private static int Priority(string op) => op switch
    {
        "||" => 1, "&&" => 2, "==" or "!=" or "<" or ">" or "<=" or ">=" => 3,
        "+" or "-" => 4, "*" or "/" => 5, "^" => 7, _ => 0
    };

    private MathExpression(string text)
    {
        var tokens = Regex.Matches(text, @"[A-Za-z]+\.\[(?:[^\]]|\]\])+\]|[\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)?|[0-9]+\.?[0-9]*|\.[0-9]+|<=|>=|==|!=|&&|\|\||\S")
            .Select(m => (Value: m.Value.ToUpperInvariant(), Pos: m.Index + 1))
            .Append((Value: "", Pos: text.Length + 1)).ToArray();
        if (tokens.Length > 257) throw new InvalidDataException("公式超過 256 個符號。");
        int i = 0;
        string Current() => tokens[i].Value;
        void Expect(string token)
        {
            if (Current() != token) throw Error(tokens[i].Pos, $"預期 {token}");
            i++;
        }

        Node Read(int minimum, int depth)
        {
            var (value, pos) = tokens[i++];
            if (depth > 32) throw Error(pos, "運算太深");
            Node node;
            if (value == "(")
            {
                node = Read(1, depth + 1);
                Expect(")");
            }
            else if (value is "+" or "-" or "!")
                node = new("u" + value, pos, [Read(6, depth + 1)]);
            else if (decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
                node = new(value, pos, [], n);
            else if (value.Length > 0 && (char.IsLetter(value[0]) || value[0] == '_'))
            {
                if (Current() == "(")
                {
                    if (!Arity.TryGetValue(value, out var count)) throw Error(pos, $"未知函數 {value}");
                    i++;
                    var args = new Node[count];
                    for (int j = 0; j < count; j++)
                    {
                        if (j > 0) Expect(",");
                        args[j] = Read(1, depth + 1);
                    }
                    Expect(")");
                    node = new(value, pos, args);
                }
                else
                {
                    variables.TryAdd(value, pos);
                    node = new(value, pos, []);
                }
            }
            else throw Error(pos, "預期數字、變數或括號");
            while (Priority(Current()) >= minimum)
            {
                var op = tokens[i++];
                var right = Read(Priority(op.Value) + (op.Value == "^" ? 0 : 1), depth + 1);
                node = new(op.Value, op.Pos, [node, right]);
            }
            return node;
        }
        root = Read(1, 1);
        if (Current() != "") throw Error(tokens[i].Pos, $"多餘符號 {Current()}");
        static int Depth(Node n) => n.Args.Length == 0 ? 1 : 1 + n.Args.Max(Depth);
        if (Depth(root) > 32) throw Error(1, "運算太深");
    }

    private static InvalidDataException Error(int pos, string reason) => new($"位置 {pos}：{reason}");

    private static decimal Power(decimal x, decimal y)
    {
        if (x == 0 && y < 0) throw new DivideByZeroException();
        if (decimal.IsInteger(y) && Math.Abs(y) <= 1024)
        {
            decimal result = 1;
            if (y < 0) x = 1 / x;
            for (int n = (int)Math.Abs(y); n > 0; n >>= 1)
            {
                if ((n & 1) != 0) result *= x;
                if (n > 1) x *= x;
            }
            return result;
        }
        if (x < 0 || Math.Abs(y) > 1024) throw new ArithmeticException();
        var approx = Math.Pow((double)x, (double)y);
        if (!double.IsFinite(approx)) throw new OverflowException();
        return decimal.Parse(approx.ToString("G14", CultureInfo.InvariantCulture),
            NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    public decimal? Evaluate(Func<string, decimal?> resolve, Action<string>? trace = null)
    {
        static decimal Bool(bool value) => value ? 1 : 0;
        decimal? Visit(Node node)
        {
            if (node.Literal is decimal literal) return literal;
            decimal? Arg(int index) => Visit(node.Args[index]);
            decimal? Compute()
            {
                if (node.Args.Length == 0) return resolve(node.Op);
                if (Arg(0) is not decimal x) return null;
                switch (node.Op)
                {
                    case "IF": return Arg(x != 0 ? 1 : 2);
                    case "&&" when x == 0: return 0;
                    case "||" when x != 0: return 1;
                    case "u+": return x;
                    case "u-": return -x;
                    case "u!": return Bool(x == 0);
                    case "ABS": return Math.Abs(x);
                    case "ROUND": return decimal.Round(x, MidpointRounding.AwayFromZero);
                    case "FLOOR": return decimal.Floor(x);
                    case "CEIL": return decimal.Ceiling(x);
                    case "SQRT": return Power(x, 0.5m);
                }
                if (Arg(1) is not decimal y) return null;
                return node.Op switch
                {
                    "+" => x + y, "-" => x - y, "*" => x * y, "/" => x / y,
                    "^" or "POW" => Power(x, y), "MIN" => Math.Min(x, y), "MAX" => Math.Max(x, y),
                    "CLAMP" => Arg(2) is decimal z ? Math.Clamp(x, y, z) : null,
                    "==" => Bool(x == y), "!=" => Bool(x != y), "<" => Bool(x < y),
                    ">" => Bool(x > y), "<=" => Bool(x <= y), ">=" => Bool(x >= y),
                    "&&" or "||" => Bool(y != 0), _ => throw Error(node.Position, "不支援的運算")
                };
            }
            try
            {
                var result = Compute();
                trace?.Invoke($"{node.Op} → {result?.ToString(CultureInfo.InvariantCulture) ?? "未知"}");
                return result;
            }
            catch (DivideByZeroException) { throw Error(node.Position, "除數不可為零"); }
            catch (OverflowException) { throw Error(node.Position, "數值溢位"); }
            catch (ArithmeticException) { throw Error(node.Position, "次方或根號超出支援範圍"); }
            catch (ArgumentException) { throw Error(node.Position, "上下限錯誤"); }
        }
        return Visit(root);
    }
}
