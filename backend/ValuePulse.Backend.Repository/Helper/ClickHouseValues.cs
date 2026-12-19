using System.Collections;
using System.Globalization;
using System.Net;
using System.Numerics;

namespace ValuePulse.Backend.Repository.Helper;

/// <summary>
/// ClickHouse values as the grid, boards and JSON can show them: exact decimals (no float rounding), arrays as lists, very large
/// integers and addresses as text, dates as dates. Pure, so each case is unit-tested.
/// </summary>
public static class ClickHouseValues
{
    public static object? Normalize(object? value)
    {
        switch (value)
        {
            case null:
            case DBNull:
                return null;
            case string:
            case bool:
            case DateTime:
            case DateTimeOffset:
            case DateOnly:
                return value;
            case decimal:
                return value;
            case BigInteger big:
                return big.ToString(CultureInfo.InvariantCulture);
            case Int128 i128:
                return i128.ToString(CultureInfo.InvariantCulture);
            case UInt128 u128:
                return u128.ToString(CultureInfo.InvariantCulture);
            case IPAddress ip:
                return ip.ToString();
            case Guid g:
                return g.ToString();
            case byte[] bytes:
                return Convert.ToHexString(bytes);
            case IDictionary dict:
            {
                // Map(K, V): shown as text so the grid keeps one value per cell
                var parts = new List<string>();
                foreach (DictionaryEntry e in dict) parts.Add($"{e.Key}: {Normalize(e.Value)}");
                return "{" + string.Join(", ", parts) + "}";
            }
            case IEnumerable seq:
            {
                var list = new List<object?>();
                foreach (var item in seq) list.Add(Normalize(item));
                return list;
            }
        }
        // ClickHouseDecimal (the driver's exact decimal) and tuples: convert when exact, otherwise keep the text
        var t = value.GetType();
        if (t.Name == "ClickHouseDecimal")
        {
            try { return Convert.ToDecimal(value, CultureInfo.InvariantCulture); }
            catch (Exception) { return Convert.ToString(value, CultureInfo.InvariantCulture); }
        }
        if (t.IsPrimitive) return value;
        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}
