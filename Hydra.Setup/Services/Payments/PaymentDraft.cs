namespace Hydra.Setup.Services.Payments;

public sealed record PaymentDraft(string Method, string? Provider, string Mode, string ClientId, string ClientSecret,
    string MerchantId, string ZarinpalMode, bool Saved)
{
    // Credentials can be tested before the shop currency is finalized. Saving checks both.
    public string? Error(string currency, bool credentialsOnly = false) => Provider switch
    {
        // Disabled checkout must never retain an active gateway.
        null when Method == "Disabled" => null,
        _ when Method != "Online" => "Select a valid payment method.",
        "PayPal" when Mode is not ("Sandbox" or "Live") => "Choose Sandbox or Live.",
        "PayPal" when string.IsNullOrWhiteSpace(ClientId) || ClientId.Contains(':') ||
            ClientId.Any(char.IsWhiteSpace) || string.IsNullOrWhiteSpace(ClientSecret) ||
            ClientSecret.Any(char.IsWhiteSpace) => "Enter the PayPal client ID and secret for this environment.",
        "PayPal" when !credentialsOnly && currency is not ("USD" or "EUR") => "Choose USD or EUR in Shop to use PayPal. No currency conversion is applied.",
        "PayPal" => null,
        "Zarinpal" when ZarinpalMode is not ("Sandbox" or "Live") => "Choose Sandbox or Live.",
        "Zarinpal" when !Guid.TryParseExact(MerchantId, "D", out var id) || id == Guid.Empty =>
            "Enter a valid Zarinpal merchant ID.",
        "Zarinpal" when currency != "IRT" => "The current Zarinpal checkout uses IRT. Update the shop currency first.",
        "Zarinpal" => null,
        _ => "Select a payment provider."
    };

    // A change of app or environment invalidates the earlier OAuth check.
    public bool MatchesPayPal(PaymentDraft? tested) => Method == "Online" && Provider == "PayPal" && tested is { Method: "Online", Provider: "PayPal" } &&
        Mode == tested.Mode && ClientId == tested.ClientId && ClientSecret == tested.ClientSecret;

    public static ReviewSection Review(PaymentDraft? draft, PaymentDraft? tested, string currency)
    {
        var error = draft?.Error(currency);
        var ready = draft is { Saved: true } && error == null;
        var mode = draft?.Provider switch { "PayPal" => draft.Mode, "Zarinpal" => draft.ZarinpalMode, _ => null };
        var status = draft?.Provider switch
        {
            "PayPal" => draft.MatchesPayPal(tested) ? "PayPal credentials verified." : "PayPal credentials unverified.",
            "Zarinpal" => "Format checked only. Merchant account unverified.",
            _ => "Online payments disabled."
        };
        return new("Payment gateway", "payment", ready, error ?? (ready ? status : "Save your payment preferences."),
            ("Method", draft?.Method), ("Provider", draft?.Provider), ("Environment", mode), ("Shop currency", currency));
    }
}
