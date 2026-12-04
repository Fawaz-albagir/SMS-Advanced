using SMS.Application.Exams;

namespace SMS.UnitTests;

public class ExamCalculatorTests
{
    private static readonly GradeBandDto[] Bands = { new(90m, "A", null, null), new(75m, "B", null, null), new(50m, "C", null, null) };

    [Theory]
    [InlineData(130, 150, 86.67)]
    [InlineData(1, 3, 33.33)]
    [InlineData(2, 3, 66.67)]
    [InlineData(0, 50, 0)]
    [InlineData(50, 50, 100)]
    public void Percent_RoundsToTwoPlaces(double marks, double max, double expected) =>
        Assert.Equal((decimal)expected, ResultCalculator.Percent((decimal)marks, (decimal)max));

    [Fact] public void Percent_OfZeroMaximum_IsZero() => Assert.Equal(0m, ResultCalculator.Percent(5m, 0m));

    [Theory]
    [InlineData(95, "A")]
    [InlineData(90, "A")]        // a band includes its own minimum
    [InlineData(89.99, "B")]
    [InlineData(75, "B")]
    [InlineData(50, "C")]
    [InlineData(49.99, null)]    // below the lowest band: no letter
    public void Letter_IsTheHighestBandReached(double pct, string? expected) =>
        Assert.Equal(expected, ResultCalculator.LetterFor((decimal)pct, Bands));

    [Fact] public void Letter_WithNoBandsConfigured_IsNull() => Assert.Null(ResultCalculator.LetterFor(80m, Array.Empty<GradeBandDto>()));

    [Fact]
    public void Rank_UsesCompetitionRanking()
    {
        var ranks = ResultCalculator.Rank(new (long, decimal)[] { (1, 90m), (2, 80m), (3, 80m), (4, 70m) });
        Assert.Equal(new[] { 1, 2, 2, 4 }, new[] { ranks[1], ranks[2], ranks[3], ranks[4] });
    }

    [Fact]
    public void Compute_AppliesPassRules_AndRanksPerClassAndGrade()
    {
        var subjects = new[] { new SubjectSpec(1, 100m, 50m), new SubjectSpec(2, 50m, 25m) };
        var students = new[]
        {
            new StudentMarks(10, 1, new Dictionary<long, decimal> { [1] = 90m, [2] = 40m }),   // 86.67 passes everything
            new StudentMarks(11, 1, new Dictionary<long, decimal> { [1] = 95m, [2] = 10m }),   // 70.00 passes overall, fails Arabic
            new StudentMarks(12, 2, new Dictionary<long, decimal> { [1] = 40m, [2] = 10m })    // 33.33 fails
        };
        var lenient = ResultCalculator.Compute(subjects, students, new ResultRules(50m, false), Bands);
        Assert.True(lenient.Single(c => c.StudentId == 11).Passed);
        Assert.False(lenient.Single(c => c.StudentId == 12).Passed);

        var strict = ResultCalculator.Compute(subjects, students, new ResultRules(50m, true), Bands);
        Assert.False(strict.Single(c => c.StudentId == 11).Passed);                             // one failed subject fails the student
        Assert.True(strict.Single(c => c.StudentId == 10).Passed);

        var a = strict.Single(c => c.StudentId == 10);
        Assert.Equal((1, 1), (a.GradeRank, a.ClassRank));
        var b = strict.Single(c => c.StudentId == 11);
        Assert.Equal((2, 2), (b.GradeRank, b.ClassRank));
        var d = strict.Single(c => c.StudentId == 12);
        Assert.Equal((3, 1), (d.GradeRank, d.ClassRank));
    }

    [Fact]
    public void Compute_MissingSubjectMark_CountsAsZero()
    {
        var subjects = new[] { new SubjectSpec(1, 100m, 50m), new SubjectSpec(2, 100m, 50m) };
        var r = ResultCalculator.Compute(subjects, new[] { new StudentMarks(1, 1, new Dictionary<long, decimal> { [1] = 80m }) }, new ResultRules(50m, false), Bands);
        Assert.Equal((80m, 200m, 40m), (r[0].Total, r[0].MaxTotal, r[0].Percentage));
        Assert.False(r[0].Passed);
    }
}
