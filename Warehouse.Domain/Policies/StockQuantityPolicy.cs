namespace Warehouse.Domain.Policies;

/// <summary>Single source for whether warehouse balances may be negative.</summary>
public sealed record StockQuantityPolicy(bool AllowNegativeStock)
{
    // Change only this value to prohibit negative balances throughout inventory operations.
    public static StockQuantityPolicy Current { get; } = new(AllowNegativeStock: true);

    public bool Allows(decimal quantity) => AllowNegativeStock || quantity >= 0;

    public void EnsureAllowed(decimal quantity)
    {
        if (!Allows(quantity))
            throw new InvalidOperationException("موجودی انبار نمی‌تواند منفی شود.");
    }
}
