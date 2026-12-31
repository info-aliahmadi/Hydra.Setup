namespace Hydra.Setup.Components;

public sealed record SetupStep(string Path, string Label)
{
    public string? Requirement => Path switch
    {
        "/database" or "/shop" or "/variants" or "/administrator" => "Required",
        _ when Services.ConfigurationReview.Optional(Path.TrimStart('/')) => "Optional",
        _ => null
    };
}
