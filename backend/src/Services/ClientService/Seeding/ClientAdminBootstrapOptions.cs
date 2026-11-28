namespace OnlineBanking.ClientService.Seeding;

public sealed class ClientAdminBootstrapOptions
{
    public const string SectionName = "AdminBootstrap";

    public string? Email { get; init; }
    public string? Password { get; init; }
    public string? FullName { get; init; }
    public string? Phone { get; init; }
    public string? TaxId { get; init; }
    public DateOnly? BirthDate { get; init; }
}
