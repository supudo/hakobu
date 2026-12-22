namespace Hakobu.Services;

using Android.BillingClient.Api;
using AppPlatform = Microsoft.Maui.ApplicationModel.Platform;

// Google Play Billing Library 9 (Xamarin.Android.Google.BillingClient 9.1.0.3; see the comment in Hakobu.csproj).
// One BillingClient for the app's life, connected on demand; Play reconnects it when its service drops
// (EnableAutoServiceReconnection). Every purchase is acknowledged once granted (Play refunds purchases not acknowledged
// within 3 days). A pending purchase (cash, bank transfer) unlocks nothing until Play reports it purchased: through the
// listener while the app runs, or at the next refresh. Play's list of owned products is complete, so a refresh that
// succeeds takes away a product that is no longer in it (refunded or revoked); a refresh that fails changes nothing.
// ITEM_ALREADY_OWNED (bought with this account, not yet known on this device) is reported as AlreadyOwned: the purchase
// sheet then offers Restore.
public static partial class Purchases {
    private static BillingClient? _client;
    private static readonly SemaphoreSlim ConnectLock = new(1, 1);
    private static readonly Dictionary<string, ProductDetails> Details = [];
    private static TaskCompletionSource<PurchaseResult>? _buying;

    private sealed class UpdatesListener : Java.Lang.Object, IPurchasesUpdatedListener {
        public void OnPurchasesUpdated(BillingResult result, IList<Purchase>? purchases) => _ = OnPurchasesUpdatedAsync(result, purchases);
    }

    private static async Task<BillingClient?> ConnectAsync() {
        await ConnectLock.WaitAsync();
        try {
            if (_client is { IsReady: true }) {
                return _client;
            }
            _client ??= BillingClient.NewBuilder(AppPlatform.AppContext)
                .SetListener(new UpdatesListener())
                .EnablePendingPurchases(PendingPurchasesParams.NewBuilder().EnableOneTimeProducts().Build())
                .EnableAutoServiceReconnection()
                .Build();
            var result = await _client.StartConnectionAsync(() => { });
            return result.ResponseCode == BillingResponseCode.Ok ? _client : null;
        } finally {
            ConnectLock.Release();
        }
    }

    private static async partial Task PlatformRefreshAsync() {
        if (await ConnectAsync() is not { } client) {
            SetReachable(false);
            return;
        }
        SetReachable(await LoadProductsAsync(client));
        await SyncPurchasesAsync(client);
    }

    // Prices of every product. Returns false when Play could not be asked (offline). A product Play does not list
    // (not created or not active in Play Console, or a build Play does not know) is simply missing from Details.
    private static async Task<bool> LoadProductsAsync(BillingClient client) {
        var products = ProductIds.Select(id => QueryProductDetailsParams.Product.NewBuilder()
            .SetProductId(id)
            .SetProductType(BillingClient.ProductType.Inapp)
            .Build()).ToList();
        var result = await client.QueryProductDetailsAsync(QueryProductDetailsParams.NewBuilder().SetProductList(products).Build());
        if (result.Result?.ResponseCode != BillingResponseCode.Ok) {
            System.Diagnostics.Debug.WriteLine($"Hakobu: product details: {result.Result?.ResponseCode} {result.Result?.DebugMessage}");
            return false;
        }
        var prices = new List<(string, decimal, string)>();
        foreach (var details in result.ProductDetailsList ?? []) {
            Details[details.ProductId] = details;
            if (details.GetOneTimePurchaseOfferDetails() is { } offer) {
                prices.Add((details.ProductId, offer.PriceAmountMicros / 1_000_000m, offer.FormattedPrice));
            }
        }
        SetPrices(prices);
        return true;
    }

    // Play's owned products replace the stored ones. Returns false when Play could not be asked.
    private static async Task<bool> SyncPurchasesAsync(BillingClient client) {
        var result = await client.QueryPurchasesAsync(QueryPurchasesParams.NewBuilder().SetProductType(BillingClient.ProductType.Inapp).Build());
        if (result.Result?.ResponseCode != BillingResponseCode.Ok) {
            Sync(null, complete: true);
            return false;
        }
        var owned = new List<string>();
        foreach (var purchase in result.Purchases ?? []) {
            if (purchase.PurchaseState == PurchaseState.Purchased) {
                owned.AddRange(purchase.Products);
            }
        }
        Sync(owned, complete: true);
        foreach (var purchase in result.Purchases ?? []) {
            if (purchase.PurchaseState == PurchaseState.Purchased) {
                await AcknowledgeAsync(client, purchase);
            }
        }
        return true;
    }

    private static async Task AcknowledgeAsync(BillingClient client, Purchase purchase) {
        if (purchase.IsAcknowledged) {
            return;
        }
        var result = await client.AcknowledgePurchaseAsync(AcknowledgePurchaseParams.NewBuilder().SetPurchaseToken(purchase.PurchaseToken).Build());
        if (result.ResponseCode != BillingResponseCode.Ok) {
            // Tried again at the next refresh.
            System.Diagnostics.Debug.WriteLine($"Hakobu: acknowledge failed: {result.ResponseCode} {result.DebugMessage}");
        }
    }

    private static async partial Task<PurchaseResult?> PlatformBuyAsync(string productId) {
        if (await ConnectAsync() is not { } client) {
            return PurchaseResult.Unavailable;
        }
        if (!Details.ContainsKey(productId) && !await LoadProductsAsync(client)) {
            return PurchaseResult.Unavailable;
        }
        if (!Details.TryGetValue(productId, out var details)) {
            // Play answered but does not sell this product to this build.
            return null;
        }
        if (AppPlatform.CurrentActivity is not { } activity) {
            return PurchaseResult.Unavailable;
        }
        var flow = BillingFlowParams.NewBuilder()
            .SetProductDetailsParamsList([BillingFlowParams.ProductDetailsParams.NewBuilder().SetProductDetails(details).Build()])
            .SetObfuscatedAccountId(AccountId())
            .Build();
        var buying = new TaskCompletionSource<PurchaseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _buying = buying;
        var launch = await MainThread.InvokeOnMainThreadAsync(() => client.LaunchBillingFlow(activity, flow));
        if (launch.ResponseCode == BillingResponseCode.ItemAlreadyOwned) {
            // Bought with this account before: the sheet offers Restore (nothing is charged).
            _buying = null;
            return PurchaseResult.AlreadyOwned;
        }
        if (launch.ResponseCode != BillingResponseCode.Ok) {
            _buying = null;
            System.Diagnostics.Debug.WriteLine($"Hakobu: billing flow: {launch.ResponseCode} {launch.DebugMessage}");
            return Map(launch.ResponseCode);
        }
        return await buying.Task;
    }

    // The answer of the purchase screen, and purchases that complete later (pending ones, or bought on another device
    // while the app runs).
    private static async Task OnPurchasesUpdatedAsync(BillingResult result, IList<Purchase>? purchases) {
        var outcome = Map(result.ResponseCode);
        try {
            if (result.ResponseCode == BillingResponseCode.Ok) {
                outcome = PurchaseResult.Failed;
                foreach (var purchase in purchases ?? []) {
                    if (purchase.PurchaseState == PurchaseState.Purchased) {
                        foreach (var product in purchase.Products) {
                            Grant(product);
                        }
                        if (_client is { } client) {
                            await AcknowledgeAsync(client, purchase);
                        }
                        outcome = PurchaseResult.Bought;
                    } else if (purchase.PurchaseState == PurchaseState.Pending && outcome != PurchaseResult.Bought) {
                        outcome = PurchaseResult.Pending;
                    }
                }
            } else if (result.ResponseCode == BillingResponseCode.ItemAlreadyOwned) {
                outcome = PurchaseResult.AlreadyOwned;
            }
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"Hakobu: purchase update failed: {ex}");
        }
        Interlocked.Exchange(ref _buying, null)?.TrySetResult(outcome);
    }

    private static PurchaseResult Map(BillingResponseCode code) => code switch {
        BillingResponseCode.Ok => PurchaseResult.Bought,
        BillingResponseCode.UserCancelled => PurchaseResult.Cancelled,
        BillingResponseCode.ServiceDisconnected or BillingResponseCode.ServiceUnavailable or BillingResponseCode.BillingUnavailable
            or BillingResponseCode.NetworkError or BillingResponseCode.ItemUnavailable or BillingResponseCode.FeatureNotSupported => PurchaseResult.Unavailable,
        _ => PurchaseResult.Failed,
    };

    // Restore on Android is the same refresh: Play lists everything bought with the account.
    private static async partial Task<PurchaseResult?> PlatformRestoreAsync() {
        if (await ConnectAsync() is not { } client || !await SyncPurchasesAsync(client)) {
            return PurchaseResult.Unavailable;
        }
        return PurchaseResult.Bought;
    }
}
