using System;
using System.Globalization;

internal sealed class Calculator
{
    readonly char[] text;
    int at;
    bool operation;

    Calculator(char[] text)
    {
        this.text = text;
    }

    public static string Evaluate(string input)
    {
        if (input.Length < 2 || input.Length > 256) return null;
        var text = input.ToCharArray();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c >= '！' && c <= '～') c = (char)(c - 0xfee0);
            if (c == '×') c = '*';
            if (c == '÷') c = '/';
            if (c == '−') c = '-';
            if (!Digit(c) && !Char.IsWhiteSpace(c) && "+-*/().=".IndexOf(c) < 0) return null;
            text[i] = c;
        }

        try
        {
            var parser = new Calculator(text);
            bool equals = parser.Take('=');
            decimal result = parser.Sum();
            if (!equals) equals = parser.Take('=');
            if (parser.at != text.Length || (!equals && !parser.operation)) return null;
            string format = Math.Abs(result) < 0.0000001m ? "G15" : "0.###############";
            return result.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException) { return null; }
        catch (ArithmeticException) { return null; }
    }

    decimal Sum()
    {
        decimal value = Product();
        while (true)
        {
            if (Take('+')) value += Product();
            else if (Take('-')) value -= Product();
            else return value;
            operation = true;
        }
    }

    decimal Product()
    {
        decimal value = Operand();
        while (true)
        {
            if (Take('*')) value *= Operand();
            else if (Take('/')) value /= Operand();
            else return value;
            operation = true;
        }
    }

    decimal Operand()
    {
        bool negative = Take('-');
        decimal value;
        if (Take('('))
        {
            value = Sum();
            if (!Take(')')) throw new FormatException();
        }
        else
        {
            int start = at;
            while (at < text.Length && (Digit(text[at]) || text[at] == '.')) at++;
            value = Decimal.Parse(new string(text, start, at - start),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        }
        return negative ? -value : value;
    }

    bool Take(char token)
    {
        while (at < text.Length && Char.IsWhiteSpace(text[at])) at++;
        if (at == text.Length || text[at] != token) return false;
        at++;
        return true;
    }

    static bool Digit(char c)
    {
        return c >= '0' && c <= '9';
    }
}
