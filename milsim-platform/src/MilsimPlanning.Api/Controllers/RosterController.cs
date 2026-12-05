using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MilsimPlanning.Api.Auth;
using MilsimPlanning.Api.Roster;

namespace MilsimPlanning.Api.Controllers;

/// <summary>
/// CSV roster import for the plan's staff. Validate never writes; commit writes only a file with no
/// errors and answers 422 with the full validation result otherwise. Permissions in <see cref="RosterService"/>.
/// </summary>
[ApiController]
[Route("api/plans/{planId:guid}/roster")]
[Authorize]
public sealed class RosterController(RosterService roster) : ControllerBase
{
    private const long MaxCsvBytes = 2 * 1024 * 1024;   // 5,000 rows fit in well under 1 MB

    [HttpPost("validate")]
    [RequestSizeLimit(MaxCsvBytes + 64 * 1024)]
    public async Task<CsvValidationResult> Validate(Guid planId, IFormFile? file, CancellationToken ct)
    {
        await using Stream csv = Open(file);
        return await roster.ValidateAsync(planId, csv, ct);
    }

    [HttpPost("commit")]
    [RequestSizeLimit(MaxCsvBytes + 64 * 1024)]
    public async Task<IActionResult> Commit(Guid planId, IFormFile? file, CancellationToken ct)
    {
        await using Stream csv = Open(file);
        (CsvValidationResult validation, RosterCommitResult? committed) = await roster.CommitAsync(planId, csv, ct);
        return committed is null ? UnprocessableEntity(validation) : Ok(committed);
    }

    private static Stream Open(IFormFile? file)
    {
        if (file is null || file.Length == 0) throw new ApiProblemException(400, "noFile", "Choose a CSV file to upload.");
        if (!file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new ApiProblemException(400, "notCsv", "The file must be a .csv.");
        if (file.Length > MaxCsvBytes) throw new ApiProblemException(413, "fileTooLarge", "A roster file can be at most 2 MB.");
        return file.OpenReadStream();
    }
}
