using Microsoft.EntityFrameworkCore;
using SMS.Application.Common;
using SMS.Application.Exams;
using SMS.Domain.Exams;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class ExamTests
{
    private sealed record Setup(Layout L, long A, long B, long C, long OtherGrade, long Exam);

    private static readonly GradeBandDto[] Bands =
    {
        new(90m, "A", "ممتاز", "Excellent"), new(80m, "B", "جيد جداً", "Very good"),
        new(70m, "C", "جيد", "Good"), new(0m, "F", "راسب", "Fail")
    };

    /// <summary>A and B in class 1A, C in 1B, D in grade 2; a draft exam for grade 1 with Math (100/50) and Arabic (50/25).</summary>
    private static async Task<Setup> BuildAsync(TestDb t)
    {
        var l = await Fx.BuildLayoutAsync(t);
        var a = (await Fx.RegisterAsync(t, l.C1A, "طالب أ", new DateOnly(2018, 1, 1))).StudentId;
        var b = (await Fx.RegisterAsync(t, l.C1A, "طالب ب", new DateOnly(2018, 2, 2))).StudentId;
        var c = (await Fx.RegisterAsync(t, l.C1B, "طالب ج", new DateOnly(2018, 3, 3))).StudentId;
        var other = (await Fx.RegisterAsync(t, l.C2A, "طالب د", new DateOnly(2017, 4, 4))).StudentId;
        await using var s = t.Scope();
        var svc = s.Svc<IExamService>();
        Fx.Ok(await svc.SetGradeBandsAsync(Bands));
        var exam = Fx.Ok(await svc.CreateExamAsync(new ExamDto(0, l.Year1, null, l.G1, "اختبار منتصف الفصل", ExamType.Midterm, new DateOnly(2026, 10, 20), ExamStatus.Draft, 0)));
        Fx.Ok(await svc.SetExamSubjectsAsync(exam, new[] { new ExamSubjectDto(l.Math, "", 100m, 50m), new ExamSubjectDto(l.Arabic, "", 50m, 25m) }));
        return new Setup(l, a, b, c, other, exam);
    }

    private static async Task EnterAllMarksAsync(TestDb t, Setup x)
    {
        await using var s = t.Scope();
        var svc = s.Svc<IExamService>();
        Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 90m, false), new MarkEntry(x.B, 60m, false), new MarkEntry(x.C, 90m, false) }));
        Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Arabic, new[] { new MarkEntry(x.A, 40m, false), new MarkEntry(x.B, null, true), new MarkEntry(x.C, 40m, false) }));
    }

    [Fact]
    public async Task GradeBands_AreSchoolDefined_Validated_AndNeedApproveRight()
    {
        await using var t = await TestDb.CreateAsync();
        t.SignInAdmin();
        await using (var s = t.Scope())
        {
            var svc = s.Svc<IExamService>();
            Fx.Ok(await svc.SetGradeBandsAsync(Bands));
            Assert.Equal(new[] { "A", "B", "C", "F" }, Fx.Ok(await svc.GetGradeBandsAsync()).Select(b => b.Letter));   // highest first

            Fx.Fails(await svc.SetGradeBandsAsync(new[] { new GradeBandDto(50m, "A", null, null), new GradeBandDto(50m, "B", null, null) }), ErrorCodes.ExamBandsInvalid);
            Fx.Fails(await svc.SetGradeBandsAsync(new[] { new GradeBandDto(50m, "A", null, null), new GradeBandDto(60m, "a", null, null) }), ErrorCodes.ExamBandsInvalid);
            Fx.Fails(await svc.SetGradeBandsAsync(new[] { new GradeBandDto(101m, "A", null, null) }), ErrorCodes.ExamBandsInvalid);
            Assert.Equal(4, Fx.Ok(await svc.GetGradeBandsAsync()).Count);                       // failed saves changed nothing
        }
        t.SignIn("Exams.View", "Exams.Edit");
        await using (var s = t.Scope())
            Fx.Fails(await s.Svc<IExamService>().SetGradeBandsAsync(Bands), ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Exam_Subjects_Validation()
    {
        await using var t = await TestDb.CreateAsync();
        var x = await BuildAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IExamService>();

        Fx.Fails(await svc.SetExamSubjectsAsync(x.Exam, new[] { new ExamSubjectDto(x.L.Math, "", 100m, 120m) }), ErrorCodes.ExamMarkMaxInvalid);
        Fx.Fails(await svc.SetExamSubjectsAsync(x.Exam, new[] { new ExamSubjectDto(x.L.Math, "", 0m, 0m) }), ErrorCodes.ExamMarkMaxInvalid);
        Fx.Fails(await svc.SetExamSubjectsAsync(x.Exam, new[] { new ExamSubjectDto(x.L.Math, "", 100m, 50m), new ExamSubjectDto(x.L.Math, "", 100m, 50m) }), ErrorCodes.Duplicate);
        Assert.Equal(2, Fx.Ok(await svc.GetExamSubjectsAsync(x.Exam)).Count);                 // nothing changed by the failures

        // Grade 3 teaches no subjects in this layout.
        var g3Exam = Fx.Ok(await svc.CreateExamAsync(new ExamDto(0, x.L.Year1, null, x.L.G3, "اختبار", ExamType.Quiz, null, ExamStatus.Draft, 0)));
        Fx.Fails(await svc.SetExamSubjectsAsync(g3Exam, new[] { new ExamSubjectDto(x.L.Math, "", 100m, 50m) }), ErrorCodes.ExamSubjectNotInGrade);

        // A subject with marks cannot be removed.
        Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Arabic, new[] { new MarkEntry(x.A, 20m, false) }));
        Fx.Fails(await svc.SetExamSubjectsAsync(x.Exam, new[] { new ExamSubjectDto(x.L.Math, "", 100m, 50m) }), ErrorCodes.ExamSubjectHasMarks);

        Fx.Fails(await svc.CreateExamAsync(new ExamDto(0, x.L.Year1, null, x.L.G1, "  ", ExamType.Quiz, null, ExamStatus.Draft, 0)), ErrorCodes.NameRequired);
        Fx.Fails(await svc.CreateExamAsync(new ExamDto(0, 9999, null, x.L.G1, "x", ExamType.Quiz, null, ExamStatus.Draft, 0)), ErrorCodes.NotFound);
    }

    [Fact]
    public async Task MarkSheet_And_SaveMarks_Rules()
    {
        await using var t = await TestDb.CreateAsync();
        var x = await BuildAsync(t);
        await using var s = t.Scope();
        var svc = s.Svc<IExamService>();

        var sheet = Fx.Ok(await svc.GetMarkSheetAsync(x.Exam, x.L.Math, x.L.C1A));
        Assert.Equal(2, sheet.Count);                                                           // only class 1A
        Assert.All(sheet, r => { Assert.Null(r.Marks); Assert.False(r.IsAbsent); });

        Fx.Fails(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 100.5m, false) }), ErrorCodes.ExamMarksInvalid);   // above maximum
        Fx.Fails(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, -1m, false) }), ErrorCodes.ExamMarksInvalid);
        Fx.Fails(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 50.123m, false) }), ErrorCodes.ExamMarksInvalid);  // 3 decimals
        Fx.Fails(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 10m, true) }), ErrorCodes.ExamMarksInvalid);       // absent with a mark
        Fx.Fails(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 10m, false), new MarkEntry(x.A, 20m, false) }), ErrorCodes.Duplicate);
        Fx.Fails(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.OtherGrade, 10m, false) }), ErrorCodes.ExamStudentNotInExam);
        Fx.Fails(await svc.SaveMarksAsync(x.Exam, 9999, new[] { new MarkEntry(x.A, 10m, false) }), ErrorCodes.NotFound);
        Assert.Equal(0, await s.Svc<AppDbContext>().Marks.CountAsync());                        // no failure wrote anything

        Assert.Equal(2, Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 89.75m, false), new MarkEntry(x.B, null, true) })));
        Assert.Equal(0, Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 89.75m, false) })));                  // identical: nothing changes
        Assert.Equal(1, Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 90m, false) })));                      // correction in place

        sheet = Fx.Ok(await svc.GetMarkSheetAsync(x.Exam, x.L.Math, x.L.C1A));
        Assert.Equal(90m, sheet.Single(r => r.StudentId == x.A).Marks);
        Assert.True(sheet.Single(r => r.StudentId == x.B).IsAbsent);

        Assert.Equal(1, Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.B, null, false) })));                     // blank clears the mark
        Assert.Equal(1, await s.Svc<AppDbContext>().Marks.CountAsync());
    }

    [Fact]
    public async Task Approve_RequiresEveryMark_ComputesRanks_AndLocksTheExam()
    {
        await using var t = await TestDb.CreateAsync();
        var x = await BuildAsync(t);

        await using (var s0 = t.Scope())
        {
            var svc = s0.Svc<IExamService>();
            Fx.Ok(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 90m, false) }));
            Fx.Fails(await svc.ApproveAsync(x.Exam), ErrorCodes.ExamMarksIncomplete);
            Fx.Fails(await svc.GetReportCardAsync(x.Exam, x.A), ErrorCodes.ExamNotApproved);
            Assert.Equal(ExamStatus.Draft, Fx.Ok(await svc.GetExamsAsync(x.L.Year1)).Single().Status);
        }
        await EnterAllMarksAsync(t, x);

        await using var s = t.Scope();
        var exams = s.Svc<IExamService>();
        Assert.Equal(3, Fx.Ok(await exams.GetResultsAsync(x.Exam)).Count);                     // live results of the draft

        Assert.Equal(3, Fx.Ok(await exams.ApproveAsync(x.Exam)));
        var results = Fx.Ok(await exams.GetResultsAsync(x.Exam));
        var a = results.Single(r => r.StudentId == x.A);
        var b = results.Single(r => r.StudentId == x.B);
        var c = results.Single(r => r.StudentId == x.C);

        Assert.Equal((130m, 150m, 86.67m), (a.Total, a.MaxTotal, a.Percentage));
        Assert.Equal("B", a.Letter);
        Assert.True(a.Passed);
        Assert.Equal((60m, 40m), (b.Total, b.Percentage));                                       // absent in Arabic counts 0
        Assert.False(b.Passed);
        Assert.Equal("F", b.Letter);
        Assert.Equal((1, 1, 3), (a.GradeRank, c.GradeRank, b.GradeRank));                        // tie for first, then rank 3
        Assert.Equal((1, 2, 1), (a.ClassRank, b.ClassRank, c.ClassRank));                        // ranked within each class
        Assert.Single(Fx.Ok(await exams.GetResultsAsync(x.Exam, x.L.C1B)));

        // Locked: nothing about the exam can change any more.
        Fx.Fails(await exams.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 100m, false) }), ErrorCodes.ExamLocked);
        Fx.Fails(await exams.SetExamSubjectsAsync(x.Exam, new[] { new ExamSubjectDto(x.L.Math, "", 100m, 50m) }), ErrorCodes.ExamLocked);
        Fx.Fails(await exams.DeleteExamAsync(x.Exam), ErrorCodes.ExamLocked);
        Fx.Fails(await exams.ApproveAsync(x.Exam), ErrorCodes.ExamLocked);
        var dto = Fx.Ok(await exams.GetExamsAsync(x.L.Year1)).Single();
        Fx.Fails(await exams.UpdateExamAsync(dto with { Name = "اسم جديد" }), ErrorCodes.ExamLocked);

        // Approved results are append-only at the data layer too.
        var db = s.Svc<AppDbContext>();
        (await db.ExamResults.FirstAsync()).Percentage = 100m;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ReportCard_ShowsSubjectsRanksAndLetters()
    {
        await using var t = await TestDb.CreateAsync();
        var x = await BuildAsync(t);
        await EnterAllMarksAsync(t, x);
        await using var s = t.Scope();
        var exams = s.Svc<IExamService>();
        Fx.Ok(await exams.ApproveAsync(x.Exam));

        var card = Fx.Ok(await exams.GetReportCardAsync(x.Exam, x.B));
        Assert.Equal("طالب ب", card.StudentNameAr);
        Assert.Equal(2, card.Subjects.Count);
        var arabic = card.Subjects.Single(r => r.SubjectNameAr == "اللغة العربية");
        Assert.True(arabic.IsAbsent);
        Assert.False(arabic.Passed);
        var math = card.Subjects.Single(r => r.SubjectNameAr == "الرياضيات");
        Assert.Equal((60m, 60m, "F"), (math.Marks, math.Percentage, math.Letter));              // 60% is below the lowest named band above 0 (C starts at 70)
        Assert.Equal((3, 3, 2, 2), (card.GradeRank, card.GradeSize, card.ClassRank, card.ClassSize));
        Assert.False(card.Passed);
        Fx.Fails(await exams.GetReportCardAsync(x.Exam, x.OtherGrade), ErrorCodes.NotFound);
    }

    [Fact]
    public async Task Delete_Draft_RemovesItsMarksAndSubjects()
    {
        await using var t = await TestDb.CreateAsync();
        var x = await BuildAsync(t);
        await EnterAllMarksAsync(t, x);
        await using var s = t.Scope();
        Fx.Ok(await s.Svc<IExamService>().DeleteExamAsync(x.Exam));
        var db = s.Svc<AppDbContext>();
        Assert.Equal((0, 0, 0), (await db.Exams.CountAsync(), await db.ExamSubjects.CountAsync(), await db.Marks.CountAsync()));
    }

    [Fact]
    public async Task Permissions_ViewEditApprove_AreSeparate()
    {
        await using var t = await TestDb.CreateAsync();
        var x = await BuildAsync(t);
        await EnterAllMarksAsync(t, x);

        t.SignIn("Exams.View");
        await using (var s = t.Scope())
        {
            var svc = s.Svc<IExamService>();
            Assert.NotEmpty(Fx.Ok(await svc.GetExamsAsync(x.L.Year1)));
            Fx.Fails(await svc.SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 10m, false) }), ErrorCodes.Forbidden);
            Fx.Fails(await svc.ApproveAsync(x.Exam), ErrorCodes.Forbidden);
            Fx.Fails(await svc.DeleteExamAsync(x.Exam), ErrorCodes.Forbidden);
        }
        t.SignIn("Exams.View", "Exams.Edit");
        await using (var s = t.Scope())
        {
            Fx.Ok(await s.Svc<IExamService>().SaveMarksAsync(x.Exam, x.L.Math, new[] { new MarkEntry(x.A, 91m, false) }));
            Fx.Fails(await s.Svc<IExamService>().ApproveAsync(x.Exam), ErrorCodes.Forbidden);   // editing marks is not approving
        }
        t.SignIn();
        await using (var s = t.Scope())
            Fx.Fails(await s.Svc<IExamService>().GetExamsAsync(x.L.Year1), ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task Approval_And_MarkChanges_AreAudited()
    {
        await using var t = await TestDb.CreateAsync();
        var x = await BuildAsync(t);
        await EnterAllMarksAsync(t, x);
        await using var s = t.Scope();
        Fx.Ok(await s.Svc<IExamService>().ApproveAsync(x.Exam));
        var ops = await s.Svc<AppDbContext>().AuditLogs.Select(a => a.Operation).ToListAsync();
        Assert.Contains("Approve", ops);
        Assert.Contains("SaveMarks", ops);
        Assert.Contains("SetGradeBands", ops);
    }
}
