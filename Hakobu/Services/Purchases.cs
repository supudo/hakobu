namespace Hakobu.Services;

using System.Globalization;
using System.Text;

public enum PurchaseResult {
    Bought,
    Pending,      // the store is waiting for the money (Android cash or bank payments, iOS Ask to Buy): nothing unlocked yet
    AlreadyOwned, // the account bought it before, this device doesn't know yet (Google Play): Restore unlocks it
    Cancelled,
    Failed,       // the store said no (payment declined, …): nothing was charged
    Unavailable,  // no store connection
}

// In-app purchases of level packs (documentation/stores/iap.md): one non-consumable product per paid pack, pack_<id>, and the
// All packs bundle, pack_all, which owns every paid pack, also packs added later.
//
// Ownership is local and offline-first: owned product ids are kept in their own preferences file (StoreFile,
// hakobu_store.xml on Android), so a pack bought once stays playable without a connection. Android's backup rules
// (Platforms/Android/Resources/xml/backup_rules.xml, data_extraction_rules.xml) take only the default preferences
// file, so a restored backup or a copied phone never marks a pack as owned: owned packs come back from the store.
//
// The store is asked (RefreshAsync) a few seconds after start (Attach, from Home; never before the first frame), when
// the app comes back to the foreground, and when the Store opens: prices (cached, so the last known ones show offline)
// and owned products. Platform halves: Platforms/Android/Services/Purchases.Android.cs (Google Play Billing Library 9:
// its owned list is complete, so a refunded pack is taken away) and Services/Purchases.StoreKit.cs (StoreKit, iOS and
// later Mac Catalyst: restore only adds, so packs are never taken away there). Other platforms (Windows) have no store.
//
// Debug builds simulate a purchase where there is no store: on Windows, and on a phone whose store does not sell the
// products to this build (a sideloaded Debug build, products not set up yet). Release builds never simulate.
public static partial class Purchases {
    private const string OwnedKey = "owned_products";   // comma-separated product ids
    private const string PricesKey = "store_prices";     // the store's last prices: "id\tamount\ttext" lines
    private const string AccountKey = "account_id";        // a random id sent with each purchase
    private const string StoreFile = "hakobu_store";      // the shared preferences name, left out of backups
#if DEBUG
    private const int SimulatedDelayMs = 1600;
#endif
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(3);
    private static readonly Lock Gate = new();
    private static readonly Lock OwnedGate = new();   // the owned list is changed from store callbacks on any thread
    private static Task? _refresh;
    private static bool _attached;
    private static Dictionary<string, StorePrice>? _prices;

    // A price as the store gave it: the amount, and the text in the player's currency and format.
    private sealed record StorePrice(decimal Amount, string Text);

    // Raised (on the main thread) after a purchase, a restore or a refresh changes what is owned, or the prices.
    public static event Action? Changed;

    // Whether the last contact with the store worked: null before the first answer, or where there is no store.
#if DEBUG
    public static bool? StoreReachable { get => DebugOffline ? false : _reachable; private set => _reachable = value; }
    private static bool? _reachable;

    // Settings › About "Store: offline" (Debug only): the store acts as unreachable (the Store's offline state, the
    // offline sheets) without turning the network off, which would also end WiFi debugging.
    public static bool DebugOffline {
        get;
        set {
            field = value;
            LastChecked = DateTime.Now;
            RaiseChanged();
            if (!value) {
                _ = RefreshAsync();
            }
        }
    }
#else
    public static bool? StoreReachable { get; private set; }
#endif

    // When the store was last asked (the Store's offline note).
    public static DateTime? LastChecked { get; private set; }

    // Every product the app sells: the paid packs and the bundle.
    public static IReadOnlyList<string> ProductIds { get; } = (string[])
        [.. PackCatalog.Paid.Select(p => p.ProductId!), PackCatalog.AllPacksProductId];

    public static bool Owns(PackInfo pack) => pack.IsFree || PurchaseRules.Owns(Owned(), pack.ProductId!, PackCatalog.AllPacksProductId);

    public static bool OwnsAllPacks => PackCatalog.Paid.All(Owns);

    // A product (a pack's or the bundle) is owned on this device, itself or through the bundle.
    public static bool OwnsProduct(string productId) => PurchaseRules.Owns(Owned(), productId, PackCatalog.AllPacksProductId);

    // The store's localized price once known (also from an earlier start), the catalog price until then.
    public static string Price(PackInfo pack) => Prices().GetValueOrDefault(pack.ProductId ?? "")?.Text ?? pack.Price;

    public static string AllPacksPrice => Prices().GetValueOrDefault(PackCatalog.AllPacksProductId)?.Text ?? PackCatalog.AllPacksPrice;

    // The given packs bought one by one ("€19.90") and what the bundle saves in percent, or null when it saves nothing
    // or the prices can't be compared (some from the store and some from the catalog).
    public static (string Separately, int Percent)? Saving(IEnumerable<PackInfo> paid) {
        var prices = Prices();
        var packs = paid.ToList();
        var known = packs.Select(p => prices.GetValueOrDefault(p.ProductId!)).ToList();
        decimal bundle;
        List<decimal> parts = [];
        string template;
        if (prices.GetValueOrDefault(PackCatalog.AllPacksProductId) is { } store && known.All(p => p != null)) {
            bundle = store.Amount;
            parts.AddRange(known.Select(p => p!.Amount));
            template = store.Text;
        } else if (!prices.ContainsKey(PackCatalog.AllPacksProductId) && known.All(p => p == null)) {
            if (!PriceText.TryParse(PackCatalog.AllPacksPrice, out bundle)) {
                return null;
            }
            foreach (var pack in packs) {
                if (!PriceText.TryParse(pack.Price, out decimal one)) {
                    return null;
                }
                parts.Add(one);
            }
            template = PackCatalog.AllPacksPrice;
        } else {
            return null;
        }
        if (PurchaseRules.SavingsPercent(bundle, parts) is not { } percent || PriceText.WithAmount(template, parts.Sum()) is not { } separately) {
            return null;
        }
        return (separately, percent);
    }

    // From Home's first load: asks the store a few seconds later, off the first frame's path.
    public static void Attach() {
        if (_attached) {
            return;
        }
        _attached = true;
        _ = Task.Run(async () => {
            await Task.Delay(StartDelay);
            await RefreshAsync();
        });
    }

    // The app came back to the foreground: a pending purchase may have gone through, or a refund come in.
    public static void OnResumed() {
        if (_attached) {
            _ = RefreshAsync();
        }
    }

    // Asks the store for prices and owned products. A refresh already running is shared. Never throws; a failure keeps
    // what is known.
    public static Task RefreshAsync() {
        lock (Gate) {
            return _refresh ??= RunRefreshAsync();
        }
    }

    private static async Task RunRefreshAsync() {
        try {
            await Task.Yield();
#if DEBUG
            if (DebugOffline) {
                LastChecked = DateTime.Now;
                return;
            }
#endif
            await PlatformRefreshAsync();
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"Hakobu: purchases refresh failed: {ex}");
            SetReachable(false);
        } finally {
            lock (Gate) {
                _refresh = null;
            }
        }
    }

    public static async Task<PurchaseResult> BuyAsync(string productId) {
        if (Owned().Contains(productId) || Owned().Contains(PackCatalog.AllPacksProductId)) {
            return PurchaseResult.Bought;
        }
#if DEBUG
        if (DebugOffline) {
            await Task.Delay(SimulatedDelayMs / 2);
            return PurchaseResult.Unavailable;
        }
#endif
        PurchaseResult? result;
        try {
            result = await PlatformBuyAsync(productId);
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"Hakobu: purchase failed: {ex}");
            result = PurchaseResult.Failed;
        }
        if (result != null) {
            return result.Value;
        }
        // The store does not sell this product to this build.
#if DEBUG
        await Task.Delay(SimulatedDelayMs);
        Grant(productId);
        return PurchaseResult.Bought;
#else
        return PurchaseResult.Unavailable;
#endif
    }

    // Asks the store for everything bought with this account (the Store's Restore button). Bought when the store
    // answered (with or without purchases), Cancelled when the player stopped it (iOS sign-in), otherwise Unavailable.
    public static async Task<PurchaseResult> RestoreAsync() {
#if DEBUG
        if (DebugOffline) {
            await Task.Delay(SimulatedDelayMs / 2);
            return PurchaseResult.Unavailable;
        }
#endif
        PurchaseResult? result;
        try {
            result = await PlatformRestoreAsync();
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"Hakobu: restore failed: {ex}");
            result = PurchaseResult.Unavailable;
        }
        if (result != null) {
            return result.Value;
        }
#if DEBUG
        await Task.Delay(SimulatedDelayMs / 2);
        RaiseChanged();
        return PurchaseResult.Bought;
#else
        return PurchaseResult.Unavailable;
#endif
    }

#if DEBUG
    // Settings › About "Own every pack" (Debug only): the All packs bundle, as a simulated purchase gives it.
    public static Task GrantAllForTesting() {
        Grant(PackCatalog.AllPacksProductId);
        return Task.CompletedTask;
    }
#endif

    // Builds before the backup rules kept the owned list in the default preferences file (which is backed up): move
    // it out. Called at start (App), before the next backup can take it.
    public static void MoveOutOfBackup() {
        if (!Preferences.Default.ContainsKey(OwnedKey)) {
            return;
        }
        var old = Preferences.Default.Get(OwnedKey, "");
        var kept = Preferences.Default.Get(OwnedKey, "", StoreFile);
        Preferences.Default.Set(OwnedKey, string.Join(',', (kept + "," + old).Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct()), StoreFile);
        Preferences.Default.Remove(OwnedKey);
    }

    // A random id passed to the store with each purchase (Play's obfuscatedAccountId, the App Store's
    // applicationUsername), made on first use; it identifies no person. Kept with the purchases, out of backups.
    private static string AccountId() {
        var id = Preferences.Default.Get(AccountKey, "", StoreFile);
        if (id.Length == 0) {
            id = Guid.NewGuid().ToString("N");
            Preferences.Default.Set(AccountKey, id, StoreFile);
        }
        return id;
    }

    private static HashSet<string> Owned() =>
        [.. Preferences.Default.Get(OwnedKey, "", StoreFile).Split(',', StringSplitOptions.RemoveEmptyEntries)];

    private static void SaveOwned(HashSet<string> owned) =>
        Preferences.Default.Set(OwnedKey, string.Join(',', owned.Order()), StoreFile);

    // A store confirmed this product as bought.
    private static void Grant(string productId) {
        lock (OwnedGate) {
            var owned = Owned();
            if (!owned.Add(productId)) {
                return;
            }
            SaveOwned(owned);
        }
        RaiseChanged();
    }

    // The store's list of bought products (null: the store could not be asked). complete: see PurchaseRules.Sync.
    private static void Sync(IEnumerable<string>? listed, bool complete) {
#if DEBUG
        const bool keep = true;
#else
        const bool keep = false;
#endif
        lock (OwnedGate) {
            var owned = Owned();
            var synced = PurchaseRules.Sync(owned, listed?.Where(ProductIds.Contains), complete, keep);
            if (synced.SetEquals(owned)) {
                return;
            }
            SaveOwned(synced);
        }
        RaiseChanged();
    }

    private static Dictionary<string, StorePrice> Prices() {
        if (_prices != null) {
            return _prices;
        }
        var prices = new Dictionary<string, StorePrice>();
        foreach (var line in Preferences.Default.Get(PricesKey, "", StoreFile).Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            var parts = line.Split('\t');
            if (parts.Length == 3 && decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal amount)) {
                prices[parts[0]] = new StorePrice(amount, parts[2]);
            }
        }
        return _prices = prices;
    }

    // The store's prices, as one answer: the ones it gave replace the stored ones.
    private static void SetPrices(IEnumerable<(string ProductId, decimal Amount, string Text)> answer) {
        var prices = new Dictionary<string, StorePrice>(Prices());
        bool changed = false;
        foreach (var (id, amount, text) in answer) {
            if (string.IsNullOrEmpty(text) || !ProductIds.Contains(id)) {
                continue;
            }
            var price = new StorePrice(amount, text);
            if (prices.GetValueOrDefault(id) != price) {
                prices[id] = price;
                changed = true;
            }
        }
        if (!changed) {
            return;
        }
        var lines = new StringBuilder();
        foreach (var (id, price) in prices) {
            lines.Append(id).Append('\t').Append(price.Amount.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(price.Text).Append('\n');
        }
        Preferences.Default.Set(PricesKey, lines.ToString(), StoreFile);
        _prices = prices;
        RaiseChanged();
    }

    private static void SetReachable(bool reachable) {
        LastChecked = DateTime.Now;
        if (StoreReachable != reachable) {
            StoreReachable = reachable;
            RaiseChanged();
        }
    }

    private static void RaiseChanged() => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());

    // Each platform: ask for prices and owned products. Buy and restore return null when the store does not sell the
    // products to this build (or there is no store): Debug builds then simulate.
    private static partial Task PlatformRefreshAsync();
    private static partial Task<PurchaseResult?> PlatformBuyAsync(string productId);
    private static partial Task<PurchaseResult?> PlatformRestoreAsync();

#if !ANDROID && !IOS && !MACCATALYST
    // No store on this platform (Windows).
    private static partial Task PlatformRefreshAsync() => Task.CompletedTask;
    private static partial Task<PurchaseResult?> PlatformBuyAsync(string productId) => Task.FromResult<PurchaseResult?>(null);
    private static partial Task<PurchaseResult?> PlatformRestoreAsync() => Task.FromResult<PurchaseResult?>(null);
#endif
}
