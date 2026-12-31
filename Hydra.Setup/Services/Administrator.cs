using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Hydra.Setup.Services;

public static class Administrator
{
    public static Check Validate(string name, string email, string phone, string password, string confirmation)
    {
        Check Invalid(string reason) => new("Administrator", reason, false);
        if (name.Trim().Length is 0 or > 100)
            return Invalid("Enter a full name of up to 100 characters.");
        if (email.Length > 254 || !MailAddress.TryCreate(email, out var address) ||
            address.Address != email || !Regex.IsMatch(email, @"\A[a-zA-Z0-9._+@-]+\z"))
            return Invalid("Enter an email address supported by Hydra sign-in.");
        if (phone.Length != 0 && !Regex.IsMatch(phone, @"\A\+?[0-9]{7,15}\z"))
            return Invalid("Enter 7–15 digits with an optional leading +.");
        if (password.Length < 12 || string.IsNullOrWhiteSpace(password))
            return Invalid("Choose a password of at least 12 characters.");
        if (password != confirmation)
            return Invalid("The two passwords do not match.");
        return new("Administrator", "Administrator details saved for this preview. No account was created.", true);
    }
}
