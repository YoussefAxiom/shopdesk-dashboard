using Microsoft.Extensions.Options;

namespace ShopDesk.Dashboard.Services;

/// <summary>
/// Configuration for the shop itself: the timezone its day starts in.
/// </summary>
public sealed class ShopOptions
{
    public const string SectionName = "Shop";

    /// <summary>IANA timezone id, e.g. "Africa/Cairo". Falls back to UTC when unknown.</summary>
    public string TimeZone { get; set; } = "UTC";
}

/// <summary>
/// One place that answers "what day is it for the shop?". The dashboard reports a
/// shop day, not the UTC day the server happens to be in, so "orders today" and the
/// revenue window line up with the owner's morning.
/// </summary>
public sealed class ShopClock
{
    private readonly TimeZoneInfo _zone;

    public ShopClock(IOptions<ShopOptions> options)
    {
        var id = options.Value.TimeZone;
        _zone = TryFind(id) ?? TimeZoneInfo.Utc;
        TimeZone = _zone;
    }

    public TimeZoneInfo TimeZone { get; }

    private static TimeZoneInfo? TryFind(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }

    /// <summary>The instant, expressed in the shop's timezone.</summary>
    public DateTimeOffset ToShop(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _zone);

    /// <summary>The shop-local calendar date of an instant.</summary>
    public DateOnly DateOf(DateTimeOffset instant) => DateOnly.FromDateTime(ToShop(instant).DateTime);

    /// <summary>The first instant of the shop day that contains <paramref name="instant"/>.</summary>
    public DateTimeOffset StartOfDay(DateTimeOffset instant)
    {
        var local = ToShop(instant);
        var date = local.Date;
        var offset = _zone.GetUtcOffset(date);
        return new DateTimeOffset(date, offset);
    }

    /// <summary>First instant of the shop day <paramref name="daysBack"/> days before the given day.</summary>
    public DateTimeOffset StartOfWindow(DateTimeOffset instant, int days)
    {
        var start = StartOfDay(instant).AddDays(-(days - 1));
        // AddDays on a DateTimeOffset keeps the offset; a DST change inside the window
        // can make that offset wrong, so re-derive it from the shop zone.
        var offset = _zone.GetUtcOffset(start.DateTime);
        return new DateTimeOffset(start.DateTime, offset);
    }
}
