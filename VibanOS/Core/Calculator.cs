namespace VibanOS.Core
{
    /// <summary>
    /// Der kleine Rechner der Suche (VIB-33): + - * / mit Punkt vor Strich, Klammern, Vorzeichen und Kommazahlen.
    /// Gerechnet wird mit Brüchen aus ganzen Zahlen: 0,1+0,2 ist dann genau 0,3, und die Ausgabe braucht keine
    /// Ländereinstellungen. Was nicht mehr hineinpasst, ergibt kein Ergebnis statt eines falschen.
    /// </summary>
    public static class Calculator
    {
        private const int Digits = 8;         // Nachkommastellen im Ergebnis, gerundet
        private const int MaxDigits = 15;     // Ziffern je eingegebener Zahl

        // Ein Bruch, Den ist immer größer als 0 und der Bruch gekürzt. long.MinValue kommt nie vor, das Vorzeichen lässt sich immer drehen.
        private struct Number { public long Num, Den; }

        // Die Eingabe beim Zerlegen. Ok wird false, sobald etwas nicht passt, und bleibt es.
        private struct Parser
        {
            public string S;
            public int At, Operators;
            public bool Ok;
        }

        /// <summary>Rechnet den Ausdruck aus. null: Es ist keine Rechnung, sie ist unvollständig, teilt durch 0 oder wird zu groß.</summary>
        public static string Evaluate(string input)
        {
            Parser p = new Parser { S = input.Replace(" ", ""), Ok = true };
            Number n = Sum(ref p);
            // Eine Zahl allein ist keine Rechnung.
            if (!p.Ok || p.At != p.S.Length || p.Operators == 0) return null;
            return Format(n);
        }

        private static char Next(ref Parser p) { return p.At < p.S.Length ? p.S[p.At] : '\0'; }

        private static Number Sum(ref Parser p)
        {
            Number a = Product(ref p);
            while (p.Ok && (Next(ref p) == '+' || Next(ref p) == '-'))
            {
                bool minus = p.S[p.At++] == '-';
                p.Operators++;
                Number b = Product(ref p);
                if (minus) b.Num = -b.Num;
                a = Make(ref p, Add(ref p, Multiply(ref p, a.Num, b.Den), Multiply(ref p, b.Num, a.Den)), Multiply(ref p, a.Den, b.Den));
            }
            return a;
        }

        private static Number Product(ref Parser p)
        {
            Number a = Factor(ref p);
            while (p.Ok && (Next(ref p) == '*' || Next(ref p) == '/'))
            {
                bool divide = p.S[p.At++] == '/';
                p.Operators++;
                Number b = Factor(ref p);
                if (divide)
                {
                    if (b.Num == 0) { p.Ok = false; return a; }
                    long num = b.Num < 0 ? -b.Den : b.Den;
                    b.Den = b.Num < 0 ? -b.Num : b.Num;
                    b.Num = num;
                }
                a = Make(ref p, Multiply(ref p, a.Num, b.Num), Multiply(ref p, a.Den, b.Den));
            }
            return a;
        }

        private static Number Factor(ref Parser p)
        {
            char c = Next(ref p);
            if (c == '-' || c == '+')
            {
                p.At++;
                Number n = Factor(ref p);
                if (c == '-') n.Num = -n.Num;
                return n;
            }
            if (c == '(')
            {
                p.At++;
                Number n = Sum(ref p);
                if (Next(ref p) == ')') p.At++;
                else p.Ok = false;
                return n;
            }
            return Literal(ref p);
        }

        // Eine Zahl, mit Komma oder Punkt.
        private static Number Literal(ref Parser p)
        {
            Number n = new Number { Den = 1 };
            int digits = 0;
            bool fraction = false;
            for (; p.At < p.S.Length; p.At++)
            {
                char c = p.S[p.At];
                if ((c == ',' || c == '.') && !fraction) { fraction = true; continue; }
                if (c < '0' || c > '9') break;
                if (++digits > MaxDigits) { p.Ok = false; return n; }
                n.Num = n.Num * 10 + (c - '0');
                if (fraction) n.Den *= 10;
            }
            if (digits == 0) p.Ok = false;
            return Make(ref p, n.Num, n.Den);
        }

        private static long Abs(long n) { return n < 0 ? -n : n; }

        private static long Multiply(ref Parser p, long a, long b)
        {
            if (a == 0 || b == 0) return 0;
            if (Abs(a) > long.MaxValue / Abs(b)) { p.Ok = false; return 0; }
            return a * b;
        }

        private static long Add(ref Parser p, long a, long b)
        {
            if (Abs(a) > long.MaxValue - Abs(b)) { p.Ok = false; return 0; }
            return a + b;
        }

        private static Number Make(ref Parser p, long num, long den)
        {
            if (!p.Ok || den == 0) return new Number { Den = 1 };
            long a = Abs(num), b = den;
            while (b != 0) { long rest = a % b; a = b; b = rest; }
            return new Number { Num = num / a, Den = den / a };
        }

        private static string Format(Number n)
        {
            long whole = Abs(n.Num) / n.Den, rest = Abs(n.Num) % n.Den, den = n.Den;
            // Platz für rest * 10. Ein so großer Nenner verliert dabei nur Stellen weit hinter der letzten gezeigten.
            if (den > long.MaxValue / 10) { den /= 10; rest /= 10; }
            long fraction = 0, one = 1;
            for (int i = 0; i < Digits; i++)
            {
                rest *= 10;
                fraction = fraction * 10 + rest / den;
                rest %= den;
                one *= 10;
            }
            if (rest * 2 >= den) fraction++;
            if (fraction == one) { whole++; fraction = 0; }
            string s = whole.ToString();
            if (fraction > 0) s += "," + (one + fraction).ToString().Substring(1).TrimEnd('0');
            return n.Num < 0 && s != "0" ? "-" + s : s;
        }
    }
}
