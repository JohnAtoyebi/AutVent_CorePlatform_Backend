using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

// Exams outside Nigeria's: Cambridge IGCSE and the UK's GCSE.
public sealed partial class EduService
{
    private sealed record NewSubject(string Code, string Name, int Questions, int Minutes, string[] Topics);

    private static readonly (string Code, string Name, string Description, NewSubject[] Subjects)[] InternationalExams =
    [
        ("IGCSE", "Cambridge IGCSE",
            "Biology, Chemistry, Physics and Economics follow the length and timing of the multiple-choice papers. Mathematics is topic practice: the real papers also mark your working.",
            [
                new("IGBIO", "IGCSE Biology", 40, 45, ["Cells and organisation", "Movement in and out of cells", "Biological molecules and enzymes", "Plant nutrition and transport", "Human nutrition", "Transport in animals", "Gas exchange and respiration", "Coordination and response", "Reproduction", "Inheritance and variation", "Ecology and human influence", "Diseases and immunity"]),
                new("IGCHM", "IGCSE Chemistry", 40, 45, ["States of matter", "Atoms, elements and compounds", "Stoichiometry", "Electrochemistry", "Chemical energetics", "Chemical reactions", "Acids, bases and salts", "The Periodic Table", "Metals", "Chemistry of the environment", "Organic chemistry", "Experimental techniques and analysis"]),
                new("IGPHY", "IGCSE Physics", 40, 45, ["Motion, forces and energy", "Thermal physics", "Waves", "Electricity and magnetism", "Nuclear physics", "Space physics"]),
                new("IGECO", "IGCSE Economics", 30, 45, ["The basic economic problem", "The allocation of resources", "Microeconomic decision makers", "Government and the macroeconomy", "Economic development", "International trade and globalisation"]),
                new("IGMTH", "IGCSE Mathematics", 20, 40, ["Number", "Algebra and graphs", "Coordinate geometry", "Geometry", "Mensuration", "Trigonometry", "Transformations and vectors", "Probability", "Statistics"]),
            ]),
        ("GCSE", "GCSE (UK)",
            "Quick practice by topic for 9–1 GCSEs. The real papers also have longer written answers, and topics vary a little between exam boards.",
            [
                new("GCBIO", "GCSE Biology", 20, 25, ["Cell biology", "Organisation", "Infection and response", "Bioenergetics", "Homeostasis and response", "Inheritance, variation and evolution", "Ecology"]),
                new("GCCHM", "GCSE Chemistry", 20, 25, ["Atomic structure and the periodic table", "Bonding, structure and properties", "Quantitative chemistry", "Chemical changes", "Energy changes", "Rate and extent of chemical change", "Organic chemistry", "Chemical analysis", "Chemistry of the atmosphere", "Using resources"]),
                new("GCPHY", "GCSE Physics", 20, 25, ["Energy", "Electricity", "Particle model of matter", "Atomic structure", "Forces", "Waves", "Magnetism and electromagnetism", "Space physics"]),
                new("GCMTH", "GCSE Mathematics", 20, 30, ["Number", "Algebra", "Ratio, proportion and rates of change", "Geometry and measures", "Probability", "Statistics"]),
            ]),
    ];

    /// <summary>
    /// Adds each international exam once, switched off, so AutVent can load and check its questions before students see it.
    /// They get subjects of their own: the Nigerian ones follow another syllabus, and their untagged questions count for any exam.
    /// An exam the admin added or deleted is left alone, so this never brings one back.
    /// </summary>
    private async Task AddInternationalExamsAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var examOrder = await unitOfWork.Query<EduExam>().MaxAsync(x => (int?)x.SortOrder, ct) ?? 0;
        var subjectOrder = await unitOfWork.Query<EduSubject>().MaxAsync(x => (int?)x.SortOrder, ct) ?? 0;
        foreach (var x in InternationalExams)
        {
            if (await unitOfWork.Query<EduExam>().AnyAsync(e => e.Code == x.Code, ct)) continue;
            var subjects = new List<(EduSubject Subject, NewSubject From)>();
            foreach (var s in x.Subjects)
            {
                var subject = await unitOfWork.Query<EduSubject>().FirstOrDefaultAsync(e => !e.IsDeleted && (e.Code == s.Code || e.Name == s.Name), ct);
                if (subject is null)
                {
                    subject = new EduSubject { Name = s.Name, Code = s.Code, SortOrder = ++subjectOrder, IsActive = true, CreatedBy = "edu-seed", DateCreated = now };
                    await unitOfWork.CreateAsync(subject, ct);
                }
                subjects.Add((subject, s));
            }
            var exam = new EduExam
            {
                Code = x.Code, Name = x.Name, Description = x.Description, CombinedDurationMinutes = 0, MaxSubjectsPerMock = 1,
                SortOrder = ++examOrder, IsActive = false, CreatedBy = "edu-seed", DateCreated = now
            };
            await unitOfWork.CreateAsync(exam, ct);
            await unitOfWork.SaveChangesAsync(ct);

            foreach (var (subject, s) in subjects)
            {
                await unitOfWork.CreateAsync(new EduExamSubject
                {
                    ExamId = exam.Id, SubjectId = subject.Id, QuestionCount = s.Questions, DurationMinutes = s.Minutes,
                    IsActive = true, CreatedBy = "edu-seed", DateCreated = now
                }, ct);
                var have = await unitOfWork.Query<EduTopic>().Where(t => t.SubjectId == subject.Id && !t.IsDeleted).Select(t => t.Name).ToListAsync(ct);
                for (var i = 0; i < s.Topics.Length; i++)
                    if (!have.Contains(s.Topics[i], StringComparer.OrdinalIgnoreCase))
                        await unitOfWork.CreateAsync(new EduTopic
                        {
                            SubjectId = subject.Id, Name = s.Topics[i], SortOrder = i, IsActive = true, CreatedBy = "edu-seed", DateCreated = now
                        }, ct);
            }
            await unitOfWork.SaveChangesAsync(ct);
        }
    }
}
