#if IOS || MACCATALYST
namespace Hakobu.Services;

using Foundation;
using StoreKit;

// StoreKit 1 (StoreKit 2 is Swift-only and .NET has no bindings for it), for iOS and later Mac Catalyst: this file is in
// Services/ rather than Platforms/iOS/ so the Mac Catalyst build can use it unchanged.
//
// The transaction observer is installed at start (StartObserving, from MauiProgram), so purchases that finish outside
// the app are delivered: Ask to Buy approvals, interrupted purchases, Family Sharing (on for every product: shared
// purchases arrive as purchased or restored transactions), purchases started from the App Store page. Every
// transaction is finished once granted. Restore asks the App Store for earlier purchases (the Store's Restore button,
// which Apple requires for non-consumables).
//
// The App Store has no silent "owned products" query here (only the receipt, which would need a server or local
// receipt checks), so a refresh only loads prices and packs are never taken away on iOS: a refunded pack stays.
#pragma warning disable CA1422 // StoreKit 1 is deprecated from iOS 18 but works and has no .NET successor.
public static partial class Purchases {
    private static readonly Dictionary<string, SKProduct> Products = [];
    private static TransactionObserver? _observer;
    private static TaskCompletionSource<PurchaseResult>? _buying;
    private static TaskCompletionSource<PurchaseResult>? _restoring;
    private static ProductsRequestDelegate? _productsDelegate;
    private static SKProductsRequest? _productsRequest;

    public static void StartObserving() {
        if (_observer is not null) {
            return;
        }
        _observer = new TransactionObserver();
        SKPaymentQueue.DefaultQueue.AddTransactionObserver(_observer);
    }

    private static async partial Task PlatformRefreshAsync() {
        StartObserving();
        SetReachable(await LoadProductsAsync());
    }

    // Prices of every product. Returns false when the App Store could not be asked (offline, or no answer in 20 s).
    private static async Task<bool> LoadProductsAsync() {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ids = NSSet.MakeNSObjectSet(ProductIds.Select(id => new NSString(id)).ToArray());
        // The request and its delegate must stay referenced until the answer arrives.
        _productsDelegate = new ProductsRequestDelegate(done);
        _productsRequest = new SKProductsRequest(ids) { Delegate = _productsDelegate };
        _productsRequest.Start();
        var first = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(20)));
        return first == done.Task && done.Task.Result;
    }

    private sealed class ProductsRequestDelegate(TaskCompletionSource<bool> done) : SKProductsRequestDelegate {
        public override void ReceivedResponse(SKProductsRequest request, SKProductsResponse response) {
            var prices = new List<(string, decimal, string)>();
            foreach (var product in response.Products) {
                Products[product.ProductIdentifier] = product;
                if (FormatPrice(product) is { } text) {
                    prices.Add((product.ProductIdentifier, (decimal)product.Price.NSDecimalValue, text));
                }
            }
            SetPrices(prices);
            done.TrySetResult(true);
        }

        public override void RequestFailed(SKRequest request, NSError error) {
            System.Diagnostics.Debug.WriteLine($"Hakobu: App Store products request failed: {error.LocalizedDescription}");
            done.TrySetResult(false);
        }
    }

    private static string? FormatPrice(SKProduct product) {
        using var formatter = new NSNumberFormatter {
            FormatterBehavior = NSNumberFormatterBehavior.Version_10_4,
            NumberStyle = NSNumberFormatterStyle.Currency,
            Locale = product.PriceLocale,
        };
        return formatter.StringFromNumber(product.Price);
    }

    private static async partial Task<PurchaseResult?> PlatformBuyAsync(string productId) {
        StartObserving();
        if (!SKPaymentQueue.CanMakePayments) {
            // Purchases turned off on this device (Screen Time).
            return PurchaseResult.Unavailable;
        }
        if (!Products.ContainsKey(productId) && !await LoadProductsAsync()) {
            return PurchaseResult.Unavailable;
        }
        if (!Products.TryGetValue(productId, out var product)) {
            // The App Store answered but does not sell this product to this build.
            return null;
        }
        var buying = new TaskCompletionSource<PurchaseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _buying = buying;
        var payment = SKMutablePayment.PaymentWithProduct(product);
        payment.ApplicationUsername = AccountId();
        SKPaymentQueue.DefaultQueue.AddPayment(payment);
        return await buying.Task;
    }

    private static async partial Task<PurchaseResult?> PlatformRestoreAsync() {
        StartObserving();
        var restoring = new TaskCompletionSource<PurchaseResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _restoring = restoring;
        SKPaymentQueue.DefaultQueue.RestoreCompletedTransactions(AccountId());
        // Restored transactions arrive (and unlock) before "finished".
        return await restoring.Task;
    }

    private sealed class TransactionObserver : SKPaymentTransactionObserver {
        public override void UpdatedTransactions(SKPaymentQueue queue, SKPaymentTransaction[] transactions) {
            foreach (var transaction in transactions) {
                var id = transaction.Payment.ProductIdentifier;
                switch (transaction.TransactionState) {
                    case SKPaymentTransactionState.Purchased:
                    case SKPaymentTransactionState.Restored:
                        Grant(id);
                        queue.FinishTransaction(transaction);
                        Interlocked.Exchange(ref _buying, null)?.TrySetResult(PurchaseResult.Bought);
                        break;
                    case SKPaymentTransactionState.Failed:
                        bool cancelled = transaction.Error?.Code == (long)SKError.PaymentCancelled;
                        queue.FinishTransaction(transaction);
                        Interlocked.Exchange(ref _buying, null)?.TrySetResult(cancelled ? PurchaseResult.Cancelled : PurchaseResult.Failed);
                        break;
                    case SKPaymentTransactionState.Deferred:
                        // Ask to Buy: waits for a parent; arrives later as Purchased (through this observer).
                        Interlocked.Exchange(ref _buying, null)?.TrySetResult(PurchaseResult.Pending);
                        break;
                }
            }
        }

        public override void RestoreCompletedTransactionsFinished(SKPaymentQueue queue)
            => Interlocked.Exchange(ref _restoring, null)?.TrySetResult(PurchaseResult.Bought);

        public override void RestoreCompletedTransactionsFailedWithError(SKPaymentQueue queue, NSError error) {
            bool cancelled = error.Code == (long)SKError.PaymentCancelled;
            Interlocked.Exchange(ref _restoring, null)?.TrySetResult(cancelled ? PurchaseResult.Cancelled : PurchaseResult.Unavailable);
        }
    }
}
#pragma warning restore CA1422
#endif
