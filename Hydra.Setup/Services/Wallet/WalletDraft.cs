using System.Globalization;

namespace Hydra.Setup.Services.Wallet;

public sealed record WalletContext(string Currency, string? Provider, bool Smtp);

// Preserve the user's amount strings during back navigation, including incomplete entries.
public sealed record AmountDraft(bool Enabled, string Minimum, string Maximum, string Presets)
{
    public static AmountDraft Defaults(string currency, bool enabled) => currency == "IRT"
        ? new(enabled, "50000", "50000000", "250000, 500000, 1000000, 2000000, 5000000, 10000000")
        : new(enabled, "0.01", "1000", "5, 10, 25, 50, 100, 200");

    public AmountConfiguration? Parse(string currency)
    {
        if (!Enabled) return new(false, null, null, []);
        bool Money(string value, out decimal amount) =>
            decimal.TryParse(value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)
            && amount is > 0 and <= 99999999999999m && decimal.Round(amount, currency == "IRT" ? 0 : 2) == amount;
        if (!Money(Minimum, out var min) || !Money(Maximum, out var max) || min > max) return null;
        var values = new SortedSet<decimal>();
        if (Presets.Length > 0)
            foreach (var item in Presets.Split(','))
                if (!Money(item, out var value) || value < min || value > max || !values.Add(value)) return null;
        return new(true, min, max, values.ToArray());
    }
}

public sealed record AmountConfiguration(bool Enabled, decimal? MinimumAmount, decimal? MaximumAmount, decimal[] Presets);

public sealed record WalletDraft(string Currency, bool Enabled, bool Checkout, bool Partial,
    AmountDraft TopUp, AmountDraft Withdrawal, bool Cards, AmountDraft Purchase, bool Redeem,
    bool Email, string Months, bool Saved)
{
    public static WalletDraft Defaults(WalletContext context)
    {
        var online = context.Provider != null;
        var currency = context.Currency;
        return new(currency, true, online, online, AmountDraft.Defaults(currency, online),
            AmountDraft.Defaults(currency, currency == "IRT"), true, AmountDraft.Defaults(currency, online),
            true, online && context.Smtp, "24", false);
    }

    public string? Error(WalletContext context)
    {
        if (context.Currency != Currency) return "Shop currency changed. Review amounts and save again.";
        if (!Enabled && (Checkout || TopUp.Enabled || Withdrawal.Enabled || Cards)) return "Enable the wallet first.";
        if (Partial && !Checkout) return "Partial payments require wallet checkout.";
        if (context.Provider == null && (Checkout || TopUp.Enabled || Purchase.Enabled))
            return "Save a compatible online provider in Payment first.";
        if (Withdrawal.Enabled && Currency != "IRT") return "Bank withdrawals require IRT.";
        if (Redeem && !Cards || Purchase.Enabled && !Redeem) return "Gift card sales require redemption to an enabled wallet.";
        if (Email && (!Purchase.Enabled || !context.Smtp)) return "Email delivery requires gift card sales and saved SMTP settings.";
        if (Purchase.Enabled && (!int.TryParse(Months, out var months) || months is < 0 or > 1200))
            return "Enter a validity period of 0 to 1200 months.";
        foreach (var (name, rule) in new[] { ("Top-up", TopUp), ("Withdrawal", Withdrawal), ("Gift card", Purchase) })
            if (rule.Parse(Currency) == null)
                return $"{name} amounts must be positive in {Currency}. Check the range, precision and unique presets.";
        return null;
    }

    // Keep the two deployment sections independent, with currency inherited from Shop.
    public object Configuration(WalletContext context)
    {
        if (Error(context) is { } error) throw new InvalidOperationException(error);
        var sale = Purchase.Parse(Currency)!;
        return new
        {
            Wallet = new { Currency, Enabled, AllowCheckout = Checkout, AllowPartialPayment = Partial,
                TopUp = TopUp.Parse(Currency), Withdrawal = Withdrawal.Parse(Currency) },
            GiftCard = new { Currency, Enabled = Cards, AllowPurchase = sale.Enabled, AllowRedemption = Redeem,
                AllowEmailDelivery = Email, ExpirationMonths = sale.Enabled ? int.Parse(Months) : 24,
                sale.MinimumAmount, sale.MaximumAmount, sale.Presets }
        };
    }

    public static ReviewSection Review(WalletDraft? draft, WalletContext context)
    {
        var error = draft?.Error(context);
        if (draft is not { Saved: true } || error != null)
            return new("Wallet and gift cards", "wallet", false, error ?? "Review and save wallet settings.");
        string Range(AmountDraft rule) => rule.Enabled ? $"{rule.Minimum}–{rule.Maximum} {context.Currency}" : "Off";
        return new("Wallet and gift cards", "wallet", true, draft.Enabled ? "Wallet enabled." : "Wallet disabled.",
            ("Checkout", !draft.Checkout ? "Off" : draft.Partial ? "Partial or full" : "Full only"),
            ("Top-ups", Range(draft.TopUp)), ("Withdrawals", Range(draft.Withdrawal)),
            ("Gift card sales", Range(draft.Purchase)), ("Redemption", draft.Redeem ? "On" : "Off"),
            ("Email delivery", draft.Email ? "On" : "Off"),
            ("Validity", !draft.Purchase.Enabled ? "—" : int.Parse(draft.Months) == 0 ? "No expiry" : draft.Months + " months"));
    }
}
