namespace Hakobu.Services;

public enum PurchaseResult {
    Bought,
    Cancelled,
    Failed,       // the store said no (payment declined, …): nothing was charged
    Unavailable,  // no store connection
}

// In-app purchases of level packs. Owned product ids are kept in Preferences so packs work offline.
//
// The Google Play Billing and StoreKit calls are not wired in yet. Until they are, a Debug build
// simulates every purchase (it succeeds after a short wait) so the screens can be tested, and a
// Release build reports the store as unavailable.
public static class Purchases {
    private const string OwnedKey = "owned_products";   // comma-separated product ids
    private const int SimulatedDelayMs = 1600;

    // Raised after a purchase or a restore changes what is owned.
    public static event Action? Changed;

    public static bool Owns(PackInfo pack) => pack.IsFree || Has(pack.ProductId!) || Has(PackCatalog.AllPacksProductId);

    public static bool OwnsAllPacks => PackCatalog.Paid.All(Owns);

    // Shown on the buttons. The store's localized price replaces the catalog price once billing is wired.
    public static string Price(PackInfo pack) => pack.Price;

    public static string AllPacksPrice => PackCatalog.AllPacksPrice;

    public static async Task<PurchaseResult> BuyAsync(string productId) {
#if DEBUG
        await Task.Delay(SimulatedDelayMs);
        Grant(productId);
        return PurchaseResult.Bought;
#else
        await Task.Yield();
        return PurchaseResult.Unavailable;
#endif
    }

    // Asks the store for everything bought with this account. Returns false when the store can't be reached.
    public static async Task<bool> RestoreAsync() {
#if DEBUG
        await Task.Delay(SimulatedDelayMs / 2);
        Changed?.Invoke();
        return true;
#else
        await Task.Yield();
        return false;
#endif
    }

    private static HashSet<string> Owned() =>
        [.. Preferences.Default.Get(OwnedKey, "").Split(',', StringSplitOptions.RemoveEmptyEntries)];

    private static bool Has(string productId) => Owned().Contains(productId);

    private static void Grant(string productId) {
        var owned = Owned();
        if (owned.Add(productId)) {
            Preferences.Default.Set(OwnedKey, string.Join(',', owned));
        }
        Changed?.Invoke();
    }
}
