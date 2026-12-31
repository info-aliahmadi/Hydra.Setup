using System.Globalization;

namespace Hydra.Setup.Services.Shipping;

// Keep incomplete input as text for back navigation. Only validated rates become installation settings.
public sealed record ShippingDraft(string Currency, string Policy, string Cost, bool ThresholdEnabled,
    string Threshold, string PaymentMode, bool Saved)
{
    public static ShippingDraft Defaults(string currency) => currency == "IRT"
        ? new(currency, "FixedRate", "100000", true, "2000000", "CustomerChoice", false)
        : new(currency, "Free", "", false, "", "CustomerChoice", false);

    public static readonly Dictionary<string, string> Modes = new()
    {
        ["CustomerChoice"] = "Customer chooses",
        ["PayNow"] = "Pay at checkout",
        ["PayOnDelivery"] = "Pay on delivery"
    };

    private bool Amount(string text, out decimal amount)
    {
        var digits = Currency is "USD" or "EUR" ? 2 : 0;
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount)
            && amount is > 0 and <= 99999999999999m && decimal.Round(amount, digits) == amount;
    }

    public string? Error(string currentCurrency)
    {
        if (Currency != currentCurrency) return "Shop currency changed. Review shipping rates and save again.";
        if (Policy == "Free") return null;
        if (Policy != "FixedRate" || !Modes.ContainsKey(PaymentMode)) return "Select a shipping policy and payment option.";
        if (Currency is not ("USD" or "EUR" or "IRT")) return "Fixed rates require IRT, USD or EUR.";
        if (!Amount(Cost, out _)) return $"Enter a positive shipping fee in {Currency} using the correct precision.";
        if (ThresholdEnabled && !Amount(Threshold, out _)) return $"Enter a positive free shipping threshold in {Currency}.";
        return null;
    }

    // Match the backend Shipping section while omitting inactive amounts and choices.
    public ShippingConfiguration Configuration(string currency)
    {
        if (Error(currency) is { } error) throw new InvalidOperationException(error);
        if (Policy == "Free") return new("Ground", Policy, 0, null, "CustomerChoice");
        Amount(Cost, out var cost);
        return new("Ground", Policy, cost,
            ThresholdEnabled && Amount(Threshold, out var threshold) ? threshold : null, PaymentMode);
    }

    public static ReviewSection Review(ShippingDraft? draft, string currency)
    {
        var error = draft?.Error(currency);
        string Money(decimal amount) => amount.ToString(currency is "USD" or "EUR" ? "N2" : "N0",
            CultureInfo.InvariantCulture) + " " + currency;
        var ready = draft is { Saved: true } && error == null;
        var rate = ready ? draft!.Configuration(currency) : null;
        return new("Shipping", "shipping", ready, error ?? (ready ? "Shipping configuration saved." : "Review and save the shipping policy."),
            ("Method", "Standard shipping (Ground)"),
            ("Shipping fee", rate == null ? null : rate.Cost == 0 ? "Free" : Money(rate.Cost)),
            ("Free shipping from", rate?.FreeShippingThreshold is decimal threshold ? Money(threshold) : "—"),
            ("Payment", rate is { Cost: > 0 } ? Modes[rate.PaymentMode] : "—"));
    }
}

public sealed record ShippingConfiguration(string Method, string Policy, decimal Cost,
    decimal? FreeShippingThreshold, string PaymentMode);
