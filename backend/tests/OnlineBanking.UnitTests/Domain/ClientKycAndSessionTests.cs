using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.UnitTests.Domain;

public sealed class ClientKycAndSessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void KycDocument_SubmitApproveAndReject_EnforcesInvariants()
    {
        var client = Client.Create(
            "Olena Koval",
            "olena@example.com",
            "+380671234567",
            new DateOnly(1998, 5, 1),
            "1234567890",
            "hashed",
            Now).Value;

        Assert.True(client.MarkKycPending(Now.AddMinutes(1)).IsSuccess);
        Assert.Equal(KycStatus.Pending, client.KycStatus);

        var docResult = ClientKycDocument.Submit(client.Id, KycDocumentType.Passport, " ab123456 ", Now.AddMinutes(1));
        Assert.True(docResult.IsSuccess);
        var doc = docResult.Value;
        Assert.Equal("AB123456", doc.DocumentNumber);
        Assert.Equal(KycDocumentStatus.Pending, doc.Status);

        var missingReasonReject = doc.Reject(Guid.NewGuid(), "  ", Now.AddMinutes(2));
        Assert.True(missingReasonReject.IsFailure);
        Assert.Equal("Clients.ReviewNoteRequired", missingReasonReject.Error.Code);

        var approveResult = doc.Approve(Guid.NewGuid(), "Verified passport", Now.AddMinutes(3));
        Assert.True(approveResult.IsSuccess);
        client.ApplyKycDecision(true, Now.AddMinutes(3));

        Assert.Equal(KycDocumentStatus.Approved, doc.Status);
        Assert.Equal(KycStatus.Verified, client.KycStatus);
        Assert.Equal("Clients.AlreadyKycVerified", client.MarkKycPending(Now.AddMinutes(4)).Error.Code);
    }

    [Fact]
    public void ClientSession_CreateIsActiveAndRevoke_BehavesPredictably()
    {
        var sessionResult = ClientSession.Create(Guid.NewGuid(), "hash-123", Now, Now.AddDays(14));
        Assert.True(sessionResult.IsSuccess);

        var session = sessionResult.Value;
        Assert.True(session.IsActive(Now.AddDays(1)));
        Assert.False(session.IsActive(Now.AddDays(14)));

        session.Revoke(Now.AddHours(2));
        Assert.False(session.IsActive(Now.AddHours(3)));
        Assert.Equal(Now.AddHours(2), session.RevokedAtUtc);
    }

    [Fact]
    public void ClientStatusHistory_Record_NormalizesReason()
    {
        var history = ClientStatusHistory.Record(
            Guid.NewGuid(),
            ClientStatus.Active,
            ClientStatus.Blocked,
            "  Fraud investigation  ",
            Guid.NewGuid(),
            Now);

        Assert.Equal(ClientStatus.Active, history.PreviousStatus);
        Assert.Equal(ClientStatus.Blocked, history.NewStatus);
        Assert.Equal("Fraud investigation", history.Reason);
    }

    [Fact]
    public void KycLifecycle_RejectsDoubleSubmitWhenPending_AndPreventsVerifiedDowngrade()
    {
        var client = Client.Create(
            "Andrii Bondar",
            "andrii@example.com",
            "+380671234568",
            new DateOnly(1995, 2, 14),
            "9876543210",
            "hashed",
            Now).Value;

        Assert.True(client.MarkKycPending(Now.AddMinutes(1)).IsSuccess);
        var duplicatePending = client.MarkKycPending(Now.AddMinutes(2));
        Assert.True(duplicatePending.IsFailure);
        Assert.Equal("Clients.KycAlreadyPending", duplicatePending.Error.Code);

        Assert.True(client.ApplyKycDecision(true, Now.AddMinutes(3)).IsSuccess);
        var downgrade = client.ApplyKycDecision(false, Now.AddMinutes(4));
        Assert.True(downgrade.IsFailure);
        Assert.Equal(ErrorType.Conflict, downgrade.Error.Type);
        Assert.Equal(KycStatus.Verified, client.KycStatus);
    }
}
