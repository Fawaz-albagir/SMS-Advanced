using Microsoft.EntityFrameworkCore;
using SMS.Application.Abstractions;
using SMS.Domain.Settings;

namespace SMS.Persistence.Services;

public sealed class SchoolInfoService : ISchoolInfoService
{
    private readonly AppDbContext _db;
    private readonly ISettingsService _settings;

    public SchoolInfoService(AppDbContext db, ISettingsService settings)
    {
        _db = db;
        _settings = settings;
    }

    public async Task<SchoolInfo> GetAsync(CancellationToken ct = default)
    {
        var year = await _db.AcademicYears.AsNoTracking()
            .Where(y => y.IsCurrent)
            .Select(y => y.Name)
            .FirstOrDefaultAsync(ct);
        var logo = await _settings.GetAsync(SettingKeys.SchoolLogoPath, ct);
        return new SchoolInfo(
            await _settings.GetAsync(SettingKeys.SchoolName, "", ct),
            await _settings.GetAsync(SettingKeys.SchoolNameEn, "", ct),
            year,
            string.IsNullOrWhiteSpace(logo) ? null : logo,
            await _settings.GetIntAsync(SettingKeys.SessionTimeoutMinutes, 30, ct));
    }
}
