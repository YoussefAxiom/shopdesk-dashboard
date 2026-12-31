namespace ShopDesk.Dashboard.Domain;

/// <summary>
/// One rule for money: two decimal places, halves rounded away from zero (the way a
/// shop rounds a price), never banker's rounding.
/// </summary>
public static class Money
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
