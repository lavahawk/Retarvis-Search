using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace EverythingToolbar.Retarvis
{
    /// <summary>Answers that need no one's help: sums, units, the time somewhere, days until a date.</summary>
    public static class Quick
    {
        /// <summary>The answer and a word on what it answers, or null.</summary>
        public static (string Answer, string Detail)? Try(string text, DateTime now)
        {
            text = text.Trim().TrimEnd('?', '=').Trim().ToLowerInvariant();
            if (text.Length is < 3 or > 90)
                return null;
            text = Regex.Replace(text, @"^(what is|what's|whats|calculate|convert)\s+", "");
            return Sum(text) ?? Units(text) ?? Clock(text, now) ?? Days(text, now);
        }

        // ── Sums ──────────────────────────────────────────────────────────────

        private static (string, string)? Sum(string text)
        {
            var sum = text.Replace('×', '*').Replace('÷', '/').Replace("**", "^");
            sum = Regex.Replace(sum, @"(?<=\d)\s*x\s*(?=[\d(])", "*");
            sum = Regex.Replace(sum, @"%\s+of\s+", "%*");
            sum = Regex.Replace(sum, @"(?<=\d),(?=\d{3})", "");
            if (!Regex.IsMatch(sum, @"^(?:sqrt|[\d\s.+\-*/^%()])+$") || !Regex.IsMatch(sum, @"\d"))
                return null;
            if (!Regex.IsMatch(sum, @"sqrt|[\d)%]\s*[+\-*/^]\s*[\d(.\-s]"))
                return null;
            // Dates, phone numbers and versions aren't sums.
            if (Regex.IsMatch(sum, @"^[\d]+(?:[-/][\d]+){2,}$") || Regex.IsMatch(sum, @"\d\s+\d|\.\d+\.") || Regex.IsMatch(sum, @"^0\d"))
                return null;
            var parser = new Parser(sum.Replace(" ", ""));
            return parser.Run() is { } value ? (Number(value), text) : null;
        }

        private static string Number(double v)
        {
            if (Math.Abs(v) is >= 1e15 or (< 1e-6 and > 0))
                return v.ToString("G8", CultureInfo.InvariantCulture);
            return Math.Round(v, Math.Abs(v) < 1 ? 8 : 6).ToString("#,0.########", CultureInfo.InvariantCulture);
        }

        private sealed class Parser(string s)
        {
            private int _at;
            private int _depth;

            public double? Run()
            {
                try
                {
                    var v = Add();
                    return _at == s.Length && double.IsFinite(v) ? v : null;
                }
                catch (FormatException)
                {
                    return null;
                }
            }

            private bool Eat(string t)
            {
                if (string.CompareOrdinal(s, _at, t, 0, t.Length) != 0)
                    return false;
                _at += t.Length;
                return true;
            }

            private double Add()
            {
                var v = Multiply(out _);
                while (true)
                {
                    var plus = Eat("+");
                    if (!plus && !Eat("-"))
                        return v;
                    var by = Multiply(out var percent);
                    if (percent) // 80 + 15 % is 15 % more than 80
                        by *= v;
                    v += plus ? by : -by;
                }
            }

            private double Multiply(out bool percent)
            {
                var v = Power(out percent);
                while (true)
                {
                    if (Eat("*"))
                        v *= Power(out _);
                    else if (Eat("/"))
                        v /= Power(out _);
                    else
                        return v;
                    percent = false;
                }
            }

            private double Power(out bool percent)
            {
                var minus = Eat("-");
                var v = One();
                if (Eat("^"))
                    v = Math.Pow(v, Power(out _));
                percent = Eat("%");
                return (minus ? -v : v) / (percent ? 100 : 1);
            }

            private double One()
            {
                if (++_depth > 60)
                    throw new FormatException();
                if (Eat("sqrt"))
                    return Math.Sqrt(One());
                if (Eat("("))
                {
                    var v = Add();
                    if (!Eat(")"))
                        throw new FormatException();
                    return v;
                }

                var from = _at;
                while (_at < s.Length && (char.IsAsciiDigit(s[_at]) || s[_at] == '.'))
                    _at++;
                return double.Parse(s.AsSpan(from, _at - from), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }

        // ── Units ─────────────────────────────────────────────────────────────

        private static readonly Dictionary<string, (string Kind, double Size, string Name)> Unit = MakeUnits();

        private static Dictionary<string, (string, double, string)> MakeUnits()
        {
            var units = new Dictionary<string, (string, double, string)>();
            void Add(string kind, double size, string names)
            {
                var all = names.Split(' ');
                foreach (var n in all)
                    units[n.Replace('_', ' ')] = (kind, size, all[0].Replace('_', ' '));
            }

            Add("length", 0.001, "mm millimeter millimeters");
            Add("length", 0.01, "cm centimeter centimeters");
            Add("length", 1, "m meter meters metre metres");
            Add("length", 1000, "km kilometer kilometers kilometres");
            Add("length", 0.0254, "in inch inches \"");
            Add("length", 0.3048, "ft foot feet '");
            Add("length", 0.9144, "yd yard yards");
            Add("length", 1609.344, "mi mile miles");
            Add("weight", 0.001, "mg milligram milligrams");
            Add("weight", 1, "g gram grams");
            Add("weight", 1000, "kg kilo kilos kilogram kilograms kgs");
            Add("weight", 28.349523125, "oz ounce ounces");
            Add("weight", 453.59237, "lb lbs pound pounds");
            Add("weight", 6350.29318, "stone");
            Add("weight", 907184.74, "tons ton");
            Add("weight", 1000000, "tonnes tonne");
            Add("volume", 1, "ml milliliter milliliters");
            Add("volume", 1000, "L l liter liters litre litres");
            Add("volume", 4.92892159375, "tsp teaspoon teaspoons");
            Add("volume", 14.78676478125, "tbsp tablespoon tablespoons");
            Add("volume", 29.5735295625, "fl_oz fluid_ounce fluid_ounces");
            Add("volume", 236.5882365, "cups cup");
            Add("volume", 473.176473, "pints pint pt");
            Add("volume", 946.352946, "quarts quart qt");
            Add("volume", 3785.411784, "gal gallon gallons");
            Add("speed", 0.44704, "mph");
            Add("speed", 1 / 3.6, "km/h kph kmh");
            Add("speed", 1, "m/s");
            Add("speed", 0.514444, "knots knot");
            Add("time", 1, "seconds second sec secs s");
            Add("time", 60, "minutes minute min mins");
            Add("time", 3600, "hours hour hr hrs h");
            Add("time", 86400, "days day");
            Add("time", 604800, "weeks week");
            Add("time", 31556952, "years year");
            Add("data", 1, "bytes byte b");
            Add("data", 1e3, "KB kb kilobyte kilobytes");
            Add("data", 1e6, "MB mb megabyte megabytes");
            Add("data", 1e9, "GB gb gigabyte gigabytes");
            Add("data", 1e12, "TB tb terabyte terabytes");
            Add("data", 1024.0 * 1024 * 1024, "GiB gib");
            Add("temperature", 0, "°F f °f fahrenheit degrees_f degrees_fahrenheit");
            Add("temperature", 0, "°C c °c celsius degrees_c degrees_celsius");
            Add("temperature", 0, "K k kelvin");
            return units;
        }

        private static (string, string)? Units(string text)
        {
            var m = Regex.Match(text, @"^(-?[\d.,]+)\s*([a-z°/'"" ]+?)\s+(?:to|in|into|as)\s+(?:an?\s+)?([a-z°/ ]+)$");
            string amount = m.Groups[1].Value,
                from = m.Groups[2].Value,
                to = m.Groups[3].Value;
            if (!m.Success)
            {
                // how many ounces in a cup, how many feet are in 2 miles
                m = Regex.Match(text, @"^how many ([a-z/ ]+?) (?:are |is )?(?:in|per) (?:(?:an?|one)\s+|([\d.,]+)\s*)?([a-z/ ]+)$");
                if (!m.Success)
                    return null;
                (amount, from, to) = (m.Groups[2].Success ? m.Groups[2].Value : "1", m.Groups[3].Value, m.Groups[1].Value);
            }

            if (
                !double.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
                || !Unit.TryGetValue(from.Trim(), out var a)
                || !Unit.TryGetValue(to.Trim(), out var b)
            )
                return null;
            // Beside a volume, ounces are fluid ones.
            if (a.Kind == "volume" && b.Name == "oz")
                b = Unit["fl oz"];
            if (b.Kind == "volume" && a.Name == "oz")
                a = Unit["fl oz"];
            if (a.Kind != b.Kind)
                return null;

            double value;
            if (a.Kind == "temperature")
            {
                var c = a.Name == "°F" ? (n - 32) / 1.8 : a.Name == "K" ? n - 273.15 : n;
                value = b.Name == "°F" ? c * 1.8 + 32 : b.Name == "K" ? c + 273.15 : c;
            }
            else
                value = n * a.Size / b.Size;

            // As many digits as are of use.
            var digits = Math.Abs(value) >= 100 ? 1 : Math.Abs(value) >= 1 ? 2 : 4;
            var shown = Math.Round(value, digits).ToString("#,0.####", CultureInfo.InvariantCulture);
            return ($"{shown} {b.Name}", $"{amount} {a.Name}");
        }

        // ── The time somewhere ────────────────────────────────────────────────

        private static readonly Dictionary<string, string> Zones = new[]
        {
            ("Eastern Standard Time", "new york,nyc,boston,miami,toronto,detroit,atlanta,washington,est,eastern,michigan,florida"),
            ("Central Standard Time", "chicago,dallas,houston,austin,texas,cst,central"),
            ("Mountain Standard Time", "denver,mst,mountain,colorado,salt lake city"),
            ("US Mountain Standard Time", "phoenix,arizona"),
            ("Pacific Standard Time", "los angeles,la,san francisco,seattle,california,vancouver,las vegas,pst,pacific"),
            ("Alaskan Standard Time", "alaska,anchorage"),
            ("Hawaiian Standard Time", "hawaii,honolulu"),
            ("GMT Standard Time", "london,uk,england,edinburgh,dublin,ireland,lisbon"),
            ("UTC", "utc,gmt"),
            ("W. Europe Standard Time", "berlin,germany,amsterdam,rome,italy,stockholm,sweden,vienna,zurich,oslo,norway"),
            ("Romance Standard Time", "paris,france,madrid,spain,brussels,copenhagen,denmark"),
            ("Central European Standard Time", "warsaw,poland"),
            ("FLE Standard Time", "helsinki,finland,kyiv,ukraine"),
            ("GTB Standard Time", "athens,greece,bucharest"),
            ("Turkey Standard Time", "istanbul,turkey"),
            ("Russian Standard Time", "moscow"),
            ("Israel Standard Time", "tel aviv,jerusalem,israel"),
            ("Arabian Standard Time", "dubai"),
            ("India Standard Time", "india,delhi,mumbai,bangalore"),
            ("SE Asia Standard Time", "bangkok,thailand,vietnam,hanoi,jakarta"),
            ("Singapore Standard Time", "singapore,manila,philippines,kuala lumpur"),
            ("China Standard Time", "beijing,shanghai,china,hong kong"),
            ("Tokyo Standard Time", "tokyo,japan,osaka"),
            ("Korea Standard Time", "seoul,korea,south korea"),
            ("AUS Eastern Standard Time", "sydney,melbourne,canberra"),
            ("E. Australia Standard Time", "brisbane"),
            ("W. Australia Standard Time", "perth"),
            ("New Zealand Standard Time", "auckland,new zealand,wellington"),
            ("E. South America Standard Time", "sao paulo,brazil,rio de janeiro"),
            ("Argentina Standard Time", "buenos aires,argentina"),
            ("Central Standard Time (Mexico)", "mexico city"),
            ("Egypt Standard Time", "cairo,egypt"),
            ("South Africa Standard Time", "johannesburg,cape town,south africa"),
        }
            .SelectMany(z => z.Item2.Split(',').Select(c => (City: c, Zone: z.Item1)))
            .ToDictionary(z => z.City, z => z.Zone);

        private static (string, string)? Clock(string text, DateTime now)
        {
            var m = Regex.Match(text, @"^(?:what time is it|current time|time|the time)(?: now)?(?: in| at)? ([a-z .]+?)(?: right now| now)?$");
            if (!m.Success)
                m = Regex.Match(text, @"^([a-z .]+?) time(?: now)?$");
            if (!m.Success || !Zones.TryGetValue(m.Groups[1].Value.Trim(), out var id))
                return null;
            try
            {
                var there = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(id));
                var day = there.Date > now.Date ? "tomorrow" : there.Date < now.Date ? "yesterday" : "today";
                var city = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(m.Groups[1].Value.Trim());
                return (there.ToString("t"), $"{city}, {day}");
            }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return null;
            }
        }

        // ── Days ──────────────────────────────────────────────────────────────

        private static (string, string)? Days(string text, DateTime now)
        {
            var m = Regex.Match(text, @"^(?:how many )?days (?:until|till|til|to|before) (.+)$");
            if (!m.Success || Date(m.Groups[1].Value, now) is not { } date)
                return null;
            var days = (date - now.Date).Days;
            return (days == 0 ? "Today" : days == 1 ? "1 day" : $"{days:#,0} days", date.ToString("dddd, MMMM d, yyyy"));
        }

        private static DateTime? Date(string name, DateTime now)
        {
            DateTime Next(int month, int day) =>
                new DateTime(now.Year, month, day) is var d && d < now.Date ? d.AddYears(1) : d;
            switch (name)
            {
                case "christmas":
                    return Next(12, 25);
                case "christmas eve":
                    return Next(12, 24);
                case "halloween":
                    return Next(10, 31);
                case "new year" or "new years" or "new year's" or "the new year":
                    return Next(1, 1);
                case "valentines day" or "valentine's day" or "valentines":
                    return Next(2, 14);
                case "thanksgiving":
                    for (var year = now.Year; ; year++)
                    {
                        var first = new DateTime(year, 11, 1);
                        var day = first.AddDays((DayOfWeek.Thursday - first.DayOfWeek + 7) % 7 + 21);
                        if (day >= now.Date)
                            return day;
                    }
            }

            if (!DateTime.TryParse(name, CultureInfo.CurrentCulture, DateTimeStyles.None, out var date))
                return null;
            return date.Date < now.Date && !Regex.IsMatch(name, @"\d{4}") ? date.Date.AddYears(1) : date.Date;
        }
    }
}
