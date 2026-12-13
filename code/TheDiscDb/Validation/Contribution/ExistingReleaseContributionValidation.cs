namespace TheDiscDb.Validation.Contribution;

using FluentResults;
using TheDiscDb.Services.Contributions;
using TheDiscDb.Web.Data;

public sealed class ExistingReleaseContributionValidation(ExistingReleaseContributionService service) : IContributionValidation
{
    public string DisplayName => "Existing Release and Disc Placement";

    public async Task<Result> Validate(UserContribution contribution, CancellationToken cancellationToken)
    {
        try
        {
            await service.ValidateAsync(contribution, cancellationToken, requireComplete: true);
            return Result.Ok();
        }
        catch (InvalidOperationException exception)
        {
            return Result.Fail(exception.Message);
        }
    }
}
