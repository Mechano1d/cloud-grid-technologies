namespace OnlineBanking.Module.Accounts.Domain;

public enum AccountType
{
    Checking = 0,
    Savings = 1
}

public enum HoldStatus
{
    Active = 0,
    Captured = 1,
    Released = 2,
    Expired = 3
}

public enum BalanceEntryType
{
    InitialDeposit = 0,
    Debit = 1,
    Credit = 2,
    HoldCapture = 3,
    Fee = 4
}
