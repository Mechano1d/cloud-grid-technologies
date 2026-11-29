namespace OnlineBanking.Module.Clients.Domain;

public enum KycStatus
{
    Unverified = 0,
    Pending = 1,
    Verified = 2,
    Rejected = 3
}

public enum KycDocumentType
{
    Passport = 0,
    IdCard = 1,
    DriverLicense = 2
}

public enum KycDocumentStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}
