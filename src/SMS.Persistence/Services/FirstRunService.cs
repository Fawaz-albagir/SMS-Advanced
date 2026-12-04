using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Application.Security;
using SMS.Domain.Academics;
using SMS.Domain.Security;
using SMS.Domain.Settings;
using SMS.Shared;

namespace SMS.Persistence.Services;

public sealed class FirstRunService : IFirstRunService
{
    private const long MaxLogoBytes = 2 * 1024 * 1024;
    private static readonly Regex UsernamePattern = new("^[A-Za-z0-9._-]{3,50}$", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly ISettingsService _settings;
    private readonly IAuditService _audit;
    private readonly IAppPaths _paths;

    public FirstRunService(AppDbContext db, IPasswordHasher hasher, ISettingsService settings, IAuditService audit, IAppPaths paths)
    {
        _db = db;
        _hasher = hasher;
        _settings = settings;
        _audit = audit;
        _paths = paths;
    }

    public async Task<bool> IsSetupRequiredAsync(CancellationToken ct = default)
        => !await _db.Users.IgnoreQueryFilters().AnyAsync(ct);

    public async Task<Result> CompleteSetupAsync(FirstRunRequest r, CancellationToken ct = default)
    {
        // Setup can only ever run once, on an empty user table.
        if (!await IsSetupRequiredAsync(ct)) return Result.Failure("Setup.AlreadyDone");

        if (string.IsNullOrWhiteSpace(r.SchoolName)) return Result.Failure("Setup.SchoolNameRequired");
        if (!UsernamePattern.IsMatch(r.AdminUsername ?? "")) return Result.Failure("Setup.UsernameInvalid");
        if (string.IsNullOrWhiteSpace(r.AdminFullName)) return Result.Failure("Setup.AdminNameRequired");
        var pwError = PasswordPolicy.Validate(r.AdminPassword, r.AdminUsername);
        if (pwError is not null) return Result.Failure(pwError);
        if (!string.IsNullOrWhiteSpace(r.Email) && !r.Email.Contains('@')) return Result.Failure("Setup.EmailInvalid");
        if (string.IsNullOrWhiteSpace(r.AcademicYearName)) return Result.Failure("Setup.YearNameRequired");
        if (r.AcademicYearEnd <= r.AcademicYearStart) return Result.Failure("Setup.YearDatesInvalid");
        if (r.Language is not ("ar" or "en")) return Result.Failure("Setup.LanguageInvalid");

        string? logoStored = null;
        if (!string.IsNullOrWhiteSpace(r.LogoSourcePath))
        {
            var logoCheck = ValidateLogo(r.LogoSourcePath);
            if (logoCheck is not null) return Result.Failure(logoCheck);
        }

        var adminRole = await _db.Roles.FirstOrDefaultAsync(x => x.Name == RoleTemplates.Administrator, ct);
        if (adminRole is null) return Result.Failure("Setup.RolesMissing");

        try
        {
            if (!string.IsNullOrWhiteSpace(r.LogoSourcePath))
                logoStored = CopyLogo(r.LogoSourcePath);

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            var user = new User
            {
                Username = r.AdminUsername.Trim(),
                NormalizedUsername = r.AdminUsername.Trim().ToLowerInvariant(),
                FullName = r.AdminFullName.Trim(),
                PasswordHash = _hasher.Hash(r.AdminPassword),
                IsActive = true,
                PreferredLanguage = r.Language
            };
            user.UserRoles.Add(new UserRole { User = user, Role = adminRole });
            _db.Users.Add(user);

            _db.AcademicYears.Add(new AcademicYear
            {
                Name = r.AcademicYearName.Trim(),
                StartDate = r.AcademicYearStart,
                EndDate = r.AcademicYearEnd,
                IsCurrent = true
            });

            await _settings.SetAsync(SettingKeys.SchoolName, r.SchoolName.Trim(), ct);
            await _settings.SetAsync(SettingKeys.SchoolNameEn, r.SchoolNameEn?.Trim() ?? "", ct);
            await _settings.SetAsync(SettingKeys.SchoolAddress, r.Address?.Trim() ?? "", ct);
            await _settings.SetAsync(SettingKeys.SchoolPhone, r.Phone?.Trim() ?? "", ct);
            await _settings.SetAsync(SettingKeys.SchoolEmail, r.Email?.Trim() ?? "", ct);
            await _settings.SetAsync(SettingKeys.SchoolLogoPath, logoStored ?? "", ct);
            await _settings.SetAsync(SettingKeys.Language, r.Language, ct);
            await _settings.SetAsync(SettingKeys.SetupCompleted, "true", ct);

            _audit.Record("Setup", "System", "1", details: $"First-run setup completed. Administrator '{user.Username}' created.");
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Result.Success();
        }
        catch
        {
            if (logoStored is not null)
            {
                try { File.Delete(Path.Combine(_paths.Attachments, logoStored)); } catch (IOException) { }
            }
            throw;
        }
    }

    private static string? ValidateLogo(string path)
    {
        if (!File.Exists(path)) return "Setup.LogoMissing";
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg")) return "Setup.LogoType";
        if (new FileInfo(path).Length > MaxLogoBytes) return "Setup.LogoTooLarge";
        return null;
    }

    /// <summary>Copies the logo into Attachments/branding and returns the path relative to the Attachments folder.</summary>
    private string CopyLogo(string source)
    {
        var ext = Path.GetExtension(source).ToLowerInvariant();
        var relative = Path.Combine("branding", "school-logo" + ext);
        var target = Path.Combine(_paths.Attachments, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
        return relative;
    }
}
