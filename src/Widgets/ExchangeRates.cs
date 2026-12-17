using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Vors
{
    internal sealed class ExchangeRates
    {
        internal const string Url = "https://eldro.ru/vibe-assets/obmen-rates.php";
        private static readonly HashSet<string> Coins = new HashSet<string> { "BTC", "USDT", "ETH", "GRAM", "TRX" };
        private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
        internal readonly Dictionary<string, decimal> Rubles = new Dictionary<string, decimal>();
        internal readonly Dictionary<string, string> Details = new Dictionary<string, string>();
        internal readonly HashSet<string> Stale = new HashSet<string>();
        internal string Date;
        internal string Json;

        private sealed class Feed
        {
            public string date { get; set; }
            public long checkedAt { get; set; }
            public Dictionary<string, long> updated { get; set; }
            public Dictionary<string, decimal> rates { get; set; }
            public Dictionary<string, object[]> frank { get; set; }
            public Dictionary<string, object[]> coins { get; set; }
            public Dictionary<string, object[]> goods { get; set; }
        }

        internal static ExchangeRates Download()
        {
            var request = (HttpWebRequest)WebRequest.Create(Url);
            request.Timeout = request.ReadWriteTimeout = 10000;
            request.AllowAutoRedirect = false;
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                char[] buffer = new char[131072];
                int size = reader.ReadBlock(buffer, 0, buffer.Length);
                if (size == buffer.Length) throw new InvalidDataException();
                return Parse(new string(buffer, 0, size));
            }
        }

        internal static ExchangeRates Parse(string json)
        {
            var feed = new JavaScriptSerializer { MaxJsonLength = 131072 }.Deserialize<Feed>(json);
            DateTime day;
            decimal usd, rub;
            if (feed == null || feed.rates == null || !feed.rates.TryGetValue("RUB", out rub) || rub != 1 ||
                !feed.rates.TryGetValue("USD", out usd) || usd <= 0 || feed.checkedAt <= 0 ||
                !DateTime.TryParseExact(feed.date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                throw new InvalidDataException();
            var book = new ExchangeRates { Date = day.ToString("dd.MM.yyyy"), Json = json };
            long cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 9 * 3600;
            long checkedAt = feed.updated != null && feed.updated.ContainsKey("rates") ? feed.updated["rates"] : feed.checkedAt;
            foreach (var pair in feed.rates)
            {
                if (pair.Value <= 0) continue;
                book.Rubles[pair.Key] = pair.Value;
                book.Details[pair.Key] = "ЦБ РФ · " + book.Date;
                if (checkedAt < cutoff) book.Stale.Add(pair.Key);
            }
            // Frankfurter lists units per USD. Coin and commodity feeds list USD per unit.
            foreach (var group in new[] { feed.frank, feed.goods, feed.coins })
            {
                if (group == null) continue;
                foreach (var pair in group)
                {
                    string code = pair.Key == "TON" ? "GRAM" : pair.Key;
                    if (book.Rubles.ContainsKey(code) || (pair.Key == "TON" && group.ContainsKey("GRAM"))) continue;
                    var row = pair.Value;
                    decimal price;
                    long retrieved;
                    if (row == null || row.Length < 3 || !Decimal.TryParse(Convert.ToString(row[0], CultureInfo.InvariantCulture),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out price) || price <= 0 ||
                        !Int64.TryParse(Convert.ToString(row[2]), out retrieved)) continue;
                    string stamp = Convert.ToString(row[1]);
                    string provider = group == feed.frank ? "Frankfurter" :
                        (code == "GAS" || code == "BRNT" || code == "WTI") ? "EIA" : "Всемирный банк";
                    if (group == feed.coins)
                    {
                        long tick;
                        if (!Int64.TryParse(stamp, out tick)) continue;
                        if (tick < cutoff) book.Stale.Add(code);
                        stamp = DateTimeOffset.FromUnixTimeSeconds(tick).ToLocalTime().ToString("dd.MM HH:mm");
                        provider = "CoinGecko";
                    }
                    else
                    {
                        DateTime date;
                        if (!DateTime.TryParseExact(stamp, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)) continue;
                        stamp = date.ToString(provider == "Всемирный банк" ? "MM.yyyy" : "dd.MM.yyyy");
                    }
                    decimal rate = group == feed.frank ? usd / price : usd * price;
                    if (rate <= 0) continue;
                    book.Rubles[code] = rate;
                    book.Details[code] = provider + " · " + stamp + "\nUSD → RUB · ЦБ РФ · " + book.Date;
                    if (checkedAt < cutoff || retrieved < cutoff) book.Stale.Add(code);
                }
            }
            if (book.Rubles.ContainsKey("XAU"))
            {
                book.Rubles["XAUG"] = book.Rubles["XAU"] / 31.1034768m;
                book.Details["XAUG"] = book.Details["XAU"];
                if (book.Stale.Contains("XAU")) book.Stale.Add("XAUG");
            }
            return book;
        }

        internal decimal? ConvertAmount(decimal? amount, string from, string to)
        {
            if (amount == null || from == to) return amount;
            decimal a, b;
            if (!Rubles.TryGetValue(from, out a) || !Rubles.TryGetValue(to, out b)) return null;
            try { return amount.Value * a / b; }
            catch (OverflowException) { return null; }
        }

        internal static bool ReadAmount(string text, out decimal? amount)
        {
            string raw = Regex.Replace(text, @"\s", "").Replace(',', '.');
            amount = null;
            if (raw == "" || raw == ".") return true;
            decimal number;
            if (!Regex.IsMatch(raw, @"^[0-9]{0,15}(\.[0-9]{0,20})?$") ||
                !Decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)) return false;
            amount = number;
            return true;
        }

        internal static string Format(decimal? amount, string code, bool entered)
        {
            if (!amount.HasValue) return "";
            decimal value = amount.Value;
            if (!entered && value != 0)
            {
                if (Coins.Contains(code) || value < 0.1m)
                    value = Decimal.Parse(value.ToString("G5", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
                else value = Math.Round(value, 2, MidpointRounding.AwayFromZero);
            }
            return value.ToString("#,0.####################", Russian);
        }
    }
}
