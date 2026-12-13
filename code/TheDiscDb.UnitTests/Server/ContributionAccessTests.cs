namespace TheDiscDb.UnitTests.Server;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Sqids;
using TheDiscDb.Services.Server;
using TheDiscDb.Web;
using TheDiscDb.Web.Data;

public class ContributionAccessTests
{
    private const string Owner = "owner-id";

    private static UserContribution Contribution(UserContributionStatus status = UserContributionStatus.Pending, bool existingRelease = false)
        => new() { Id = 7, UserId = Owner, Status = status, Target = existingRelease ? new UserContributionTarget() : null };

    private static UserContributionBoxset Boxset(UserContributionStatus status = UserContributionStatus.Pending)
        => new() { Id = 9, UserId = Owner, Status = status };

    [Test]
    public async Task CheckImageEdit_GrantsOwnerOfEditableContribution()
    {
        var contribution = Contribution(UserContributionStatus.ChangesRequested);

        var access = ContributionAccess.CheckImageEdit(contribution, Owner);

        await Assert.That(access is AccessGranted<UserContribution>(var granted) && granted == contribution).IsTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("someone-else")]
    public async Task CheckImageEdit_ForbidsNonOwners(string? userId)
    {
        await Assert.That(ContributionAccess.CheckImageEdit(Contribution(), userId) is AccessForbidden).IsTrue();
        await Assert.That(ContributionAccess.CheckImageEdit(Boxset(), userId) is AccessForbidden).IsTrue();
    }

    [Test]
    public async Task CheckImageEdit_ReportsMissingEntities()
    {
        await Assert.That(ContributionAccess.CheckImageEdit((UserContribution?)null, Owner) is AccessNotFound).IsTrue();
        await Assert.That(ContributionAccess.CheckImageEdit((UserContributionBoxset?)null, Owner) is AccessNotFound).IsTrue();
    }

    [Test]
    public async Task CheckImageEdit_ExistingReleaseImagesAreReadOnly()
    {
        var access = ContributionAccess.CheckImageEdit(Contribution(existingRelease: true), Owner);

        await Assert.That(access is AccessReadOnly(var reason) ? reason : null)
            .IsEqualTo("Release images are read-only when adding missing discs.");
    }

    [Test]
    [Arguments(UserContributionStatus.ReadyForReview)]
    [Arguments(UserContributionStatus.Approved)]
    [Arguments(UserContributionStatus.Imported)]
    public async Task CheckImageEdit_LockedStatusesAreReadOnly(UserContributionStatus status)
    {
        var contribution = ContributionAccess.CheckImageEdit(Contribution(status), Owner);
        var boxset = ContributionAccess.CheckImageEdit(Boxset(status), Owner);

        await Assert.That(contribution is AccessReadOnly(var contributionReason) ? contributionReason : null)
            .IsEqualTo($"Cannot edit images for a contribution with status '{status}'.");
        await Assert.That(boxset is AccessReadOnly(var boxsetReason) ? boxsetReason : null)
            .IsEqualTo($"Cannot edit images for a boxset with status '{status}'.");
    }

    [Test]
    public async Task ToDeniedResult_PreservesStatusCodesAndMessages()
    {
        var invalid = ContributionAccess.ToDeniedResult<UserContribution>(new AccessInvalidId(), "Contribution");
        var missing = ContributionAccess.ToDeniedResult<UserContributionBoxset>(new AccessNotFound(), "Boxset");
        var forbidden = ContributionAccess.ToDeniedResult<UserContribution>(new AccessForbidden(), "Contribution");
        var readOnly = ContributionAccess.ToDeniedResult<UserContribution>(new AccessReadOnly("locked"), "Contribution");

        await Assert.That(invalid is BadRequest<string> { Value: "Invalid contribution ID." }).IsTrue();
        await Assert.That(missing is NotFound<string> { Value: "Boxset not found." }).IsTrue();
        await Assert.That(forbidden is ForbidHttpResult).IsTrue();
        await Assert.That(readOnly is BadRequest<string> { Value: "locked" }).IsTrue();
    }

    [Test]
    public async Task LoadContributionForImageEdit_DecodesAndLoads()
    {
        var encoder = new IdEncoder(new SqidsEncoder<int>());
        await using var db = new SqlServerDataContext(new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        var contribution = Contribution();
        db.UserContributions.Add(contribution);
        await db.SaveChangesAsync();

        var granted = await ContributionAccess.LoadContributionForImageEdit(db, encoder, encoder.Encode(contribution.Id), Owner, CancellationToken.None);
        var invalid = await ContributionAccess.LoadContributionForImageEdit(db, encoder, encoder.Encode(0), Owner, CancellationToken.None);
        var missing = await ContributionAccess.LoadContributionForImageEdit(db, encoder, encoder.Encode(12345), Owner, CancellationToken.None);

        await Assert.That(granted is AccessGranted<UserContribution>).IsTrue();
        await Assert.That(invalid is AccessInvalidId).IsTrue();
        await Assert.That(missing is AccessNotFound).IsTrue();
    }
}
