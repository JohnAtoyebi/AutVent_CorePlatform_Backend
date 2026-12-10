using System.Globalization;
using System.Net;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

public static class EmailTemplates
{
    /// <summary>The code asked for at sign-in when two-step sign-in is on.</summary>
    public static EmailMessage SignInCode(
        string toEmail,
        string fullName,
        string code,
        DateTime expiresAtUtc,
        IOptions<EmailOptions> options)
    {
        var templates = options.Value.Resend.Templates;
        // Falls back to the verification-code template until a dedicated one exists.
        var templateAlias = string.IsNullOrWhiteSpace(templates.SignInCode)
            ? templates.OtpVerification
            : templates.SignInCode;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("SignInCode template alias is not configured.");
        }

        var expiryMinutes = (int)Math.Ceiling((expiresAtUtc - DateTime.UtcNow).TotalMinutes);

        return new EmailMessage
        {
            To = toEmail,
            Subject = $"{code} is your AutVent sign-in code",
            TemplateAlias = templateAlias,
            Kind = "sign-in-code",
            ExpiresAtUtc = expiresAtUtc,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = fullName.Split(' ')[0],
                ["code"] = code,
                ["otp"] = code,
                ["expiryMinutes"] = expiryMinutes,
                ["year"] = expiresAtUtc.Year
            }
        };
    }

    /// <summary>
    /// The code email in AutVent Edu's look, for a new account (verify) or a sign-in. Nobody can get in without their
    /// code, so AutVent's own code email goes out when the Edu one isn't set up or can't be sent.
    /// </summary>
    public static EmailMessage EduCode(
        string toEmail, string fullName, string code, DateTime expiresAtUtc, bool signingIn, IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.EduCode;
        var plain = signingIn
            ? SignInCode(toEmail, fullName, code, expiresAtUtc, options)
            : OtpVerification(toEmail, fullName, code, expiresAtUtc, options);
        if (string.IsNullOrWhiteSpace(templateAlias)) return plain;

        return new EmailMessage
        {
            To = toEmail,
            Subject = signingIn ? $"{code} is your AutVent Edu sign-in code" : $"{code} is your AutVent Edu code",
            TemplateAlias = templateAlias,
            Kind = signingIn ? "edu-sign-in-code" : "edu-email-verification",
            Fallback = plain,
            FromName = "AutVent Edu",
            ExpiresAtUtc = expiresAtUtc,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = Encode(FirstNameOrFallback(fullName)),
                ["eyebrow"] = signingIn ? "Sign in" : "One last step",
                ["heading"] = signingIn ? "Your sign-in code" : "Verify your email",
                ["introLine"] = signingIn
                    ? "Type this code on AutVent Edu to finish signing in."
                    : "Type this code on AutVent Edu to finish creating your account.",
                ["code"] = code,
                ["expiryMinutes"] = (int)Math.Ceiling((expiresAtUtc - DateTime.UtcNow).TotalMinutes),
                ["footerLine"] = signingIn
                    ? "Not you? Someone has your password. Change it on AutVent Edu and don't share this code."
                    : "Didn't sign up? Ignore this email. Never share this code with anyone.",
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    public static EmailMessage OtpVerification(
        string toEmail,
        string fullName,
        string otpCode,
        DateTime expiresAtUtc,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.OtpVerification;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("OtpVerification template alias is not configured.");
        }

        var expiryMinutes = (int)Math.Ceiling((expiresAtUtc - DateTime.UtcNow).TotalMinutes);

        return new EmailMessage
        {
            To = toEmail,
            Subject = "Verify your email",
            TemplateAlias = templateAlias,
            Kind = "email-verification",
            ExpiresAtUtc = expiresAtUtc,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = fullName.Split(' ')[0],
                ["otp"] = otpCode,
                ["expiryMinutes"] = expiryMinutes,
                ["year"] = expiresAtUtc.Year
            }
        };
    }

    public static EmailMessage PasswordReset(
        string toEmail,
        string fullName,
        string loginLink,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.PasswordReset;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("PasswordReset template alias is not configured.");
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = "Password Reset Successful",
            TemplateAlias = templateAlias,
            Kind = "password-reset",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = fullName.Split(' ')[0],
                ["loginLink"] = loginLink,
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    /// <summary>
    /// Sent to the owner when they create their workspace: what they signed up for, when the free
    /// trial ends, and the first few things to do for their kind of organization.
    /// </summary>
    public static EmailMessage BusinessWelcome(
        string toEmail,
        string fullName,
        string businessName,
        OrganizationType organizationType,
        string planName,
        DateTime trialEndDateUtc,
        string dashboardLink,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.BusinessWelcome;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("BusinessWelcome template alias is not configured.");
        }

        var trialDays = Math.Max(1, (int)Math.Round((trialEndDateUtc - DateTime.UtcNow).TotalDays));
        var steps = organizationType switch
        {
            OrganizationType.Church => new[]
            {
                "Add your members and workers, or import them from a spreadsheet.",
                "Set up giving so members can give online and get a receipt.",
                "Schedule your services and events, then take attendance.",
            },
            OrganizationType.Ngo => new[]
            {
                "Add your volunteers and the people you serve.",
                "Record donations and track your programme spending.",
                "Plan your programmes and events, and assign volunteers.",
            },
            OrganizationType.Association => new[]
            {
                "Add your members, or import them from a spreadsheet.",
                "Set up dues so members get reminders and receipts.",
                "Schedule your meetings and post announcements.",
            },
            _ => new[]
            {
                "Finish setting up your workspace details.",
                "Invite your team and choose what each person can see.",
                "Turn on the modules that match how you work.",
            },
        };

        return new EmailMessage
        {
            To = toEmail,
            Subject = "Welcome to AutVent",
            TemplateAlias = templateAlias,
            Kind = "business-welcome",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = Encode(FirstNameOrFallback(fullName)),
                ["businessName"] = Encode(businessName),
                ["planName"] = Encode(planName),
                ["trialDays"] = trialDays,
                ["trialEndDate"] = Encode(FormatDate(trialEndDateUtc)),
                ["stepsHtml"] = StepsHtml(steps),
                ["dashboardLink"] = Encode(dashboardLink),
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    /// <summary>
    /// Tells the owner their free trial or paid plan now runs longer, whether an admin extended it
    /// or they redeemed a code.
    /// </summary>
    public static EmailMessage SubscriptionExtended(
        string toEmail,
        string fullName,
        string businessName,
        bool isTrial,
        string planName,
        int daysAdded,
        DateTime newEndDateUtc,
        string? note,
        string? couponCode,
        string billingLink,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.SubscriptionExtended;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("SubscriptionExtended template alias is not configured.");
        }

        var heading = isTrial ? "Your free trial has been extended" : "Your plan has been extended";
        var what = isTrial ? $"free trial of the {planName} plan" : $"{planName} plan";
        var daysText = daysAdded == 1 ? "1 more day" : $"{daysAdded:N0} more days";
        var intro = couponCode is not null
            ? $"Your code {couponCode} worked. {businessName} now has {daysText} on its {what}."
            : $"Good news: we've given {businessName} {daysText} on its {what}.";

        return new EmailMessage
        {
            To = toEmail,
            Subject = heading,
            TemplateAlias = templateAlias,
            Kind = "subscription-extended",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = Encode(FirstNameOrFallback(fullName)),
                ["businessName"] = Encode(businessName),
                ["heading"] = Encode(heading),
                ["introLine"] = Encode(intro),
                ["planName"] = Encode(planName),
                ["daysAdded"] = Encode(daysText),
                ["newEndDate"] = Encode(FormatDate(newEndDateUtc)),
                ["noteHtml"] = string.IsNullOrWhiteSpace(note)
                    ? string.Empty
                    : "<p class=\"av-body\" style=\"margin:20px 0 0 0;padding:14px 16px;background:#F8FAFC;border-left:3px solid #2563EB;border-radius:6px;font-family:'Inter', Arial, Helvetica, sans-serif;font-size:15px;line-height:24px;color:#334155\">"
                      + Encode(note.Trim()) + "</p>",
                ["billingLink"] = Encode(billingLink),
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    /// <summary>"Friday, 3 January 2027" in West Africa Time.</summary>
    private static string FormatDate(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).AddHours(1).ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture);

    private static string StepsHtml(IEnumerable<string> steps)
    {
        var rows = steps.Select((step, i) =>
            "<tr><td valign=\"top\" style=\"padding:8px 12px 8px 0;width:28px\">"
            + "<span style=\"display:inline-block;width:24px;height:24px;border-radius:12px;background:#EFF6FF;color:#2563EB;font-family:'Inter', Arial, Helvetica, sans-serif;font-size:13px;font-weight:600;line-height:24px;text-align:center\">"
            + (i + 1) + "</span></td>"
            + "<td style=\"padding:8px 0;font-family:'Inter', Arial, Helvetica, sans-serif;font-size:15px;line-height:24px;color:#334155\">"
            + Encode(step) + "</td></tr>");
        return "<table width=\"100%\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" role=\"presentation\"><tbody>"
               + string.Concat(rows) + "</tbody></table>";
    }

    /// <summary>What someone signed up to AutVent Edu as, for the welcome email.</summary>
    public enum EduWelcomeRole { Student, Parent, StudentAndParent, Tutor }

    /// <summary>
    /// Sent once when someone first sets up AutVent Edu: what to do first as a student, a parent or a tutor.
    /// Drawn in Edu's own look (the edu-welcome template), not the main AutVent emails'.
    /// </summary>
    public static EmailMessage EduWelcome(
        string toEmail,
        string fullName,
        EduWelcomeRole role,
        bool tutorNeedsReview,
        string eduLink,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.EduWelcome;
        if (string.IsNullOrWhiteSpace(templateAlias))
            throw new InvalidOperationException("EduWelcome template alias is not configured.");

        var (heading, intro, steps, ctaLabel, ctaPath) = role switch
        {
            EduWelcomeRole.Tutor => (
                "Welcome to AutVent Edu",
                tutorNeedsReview
                    ? "Thanks for applying to teach. AutVent checks every tutor first, which usually takes a day or two. We'll let you know when you're approved."
                    : "You're set up to teach. Your questions and courses can reach students straight away.",
                new[]
                {
                    "Add questions for open practice. AutVent checks each one before students see it.",
                    "Create a course for your own students and share its 6-character join code.",
                    "Turn on certificates so students who reach your pass mark get one they can share.",
                },
                "Go to your tutor page", "/tutor"),
            EduWelcomeRole.Parent => (
                "Welcome to AutVent Edu",
                "You can now follow your child's practice: scores by subject, mock results and how often they practise.",
                new[]
                {
                    "Ask your child to open Account, then Parent code, in their AutVent Edu account.",
                    "Enter that code on your My children page. Each code works once.",
                    "Check in each week to see which subjects need more practice.",
                },
                "Follow your child", "/parent"),
            EduWelcomeRole.StudentAndParent => (
                "Welcome to AutVent Edu",
                "You can practise for your own exams and follow your child's scores from the same account.",
                new[]
                {
                    "Start a practice in a subject you're writing. Every answer comes with an explanation.",
                    "Sit a timed mock exam to see where you stand.",
                    "Add your child with the parent code from their account to follow their scores.",
                },
                "Start practising", "/home"),
            _ => (
                "Let's get you exam-ready",
                "Your free plan is ready. Practise exam-style questions with every answer explained, and sit timed mock exams.",
                new[]
                {
                    "Start a practice in a subject you're writing. Check each answer as you go.",
                    "Sit a timed mock exam, the way the real exam runs.",
                    "Got a tutor? Join their course with the 6-character code they give you.",
                },
                "Start practising", "/home"),
        };

        return new EmailMessage
        {
            To = toEmail,
            Subject = role == EduWelcomeRole.Tutor ? "Welcome to AutVent Edu, tutor" : "Welcome to AutVent Edu",
            TemplateAlias = templateAlias,
            Kind = "edu-welcome",
            FromName = "AutVent Edu",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = Encode(FirstNameOrFallback(fullName)),
                ["heading"] = Encode(heading),
                ["introLine"] = Encode(intro),
                ["stepsHtml"] = EduStepsHtml(steps),
                ["ctaLabel"] = Encode(ctaLabel),
                ["ctaLink"] = Encode(eduLink.TrimEnd('/') + ctaPath),
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    /// <summary>
    /// Any other AutVent Edu email (results, weekly summary, tutor decisions), in Edu's look: the
    /// edu-notice template. bodyHtml and footerHtml are built and encoded by the caller.
    /// </summary>
    public static EmailMessage EduNotice(
        string toEmail, string fullName, string subject, string eyebrow, string heading, string intro,
        string bodyHtml, string ctaLabel, string ctaLink, string footerHtml, string kind, IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.EduNotice;
        if (string.IsNullOrWhiteSpace(templateAlias))
            throw new InvalidOperationException("EduNotice template alias is not configured.");
        return new EmailMessage
        {
            To = toEmail,
            Subject = subject,
            TemplateAlias = templateAlias,
            Kind = kind,
            FromName = "AutVent Edu",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = Encode(FirstNameOrFallback(fullName)),
                ["eyebrow"] = Encode(eyebrow),
                ["heading"] = Encode(heading),
                ["introLine"] = Encode(intro),
                ["bodyHtml"] = bodyHtml,
                ["ctaLabel"] = Encode(ctaLabel),
                ["ctaLink"] = Encode(ctaLink),
                ["footerHtml"] = footerHtml,
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    /// <summary>The reset link for someone who asked from AutVent Edu. It opens Edu's own page.</summary>
    public static EmailMessage EduForgotPassword(
        string toEmail, string fullName, string resetLink, DateTime expiresAtUtc, IOptions<EmailOptions> options)
    {
        var message = EduNotice(
            toEmail, fullName,
            subject: "Reset your AutVent Edu password",
            eyebrow: "Password reset",
            heading: "Choose a new password",
            intro: "You asked to reset your AutVent Edu password. Use the button below.",
            bodyHtml: $"<p style=\"margin:0;font-size:15px;line-height:1.6;color:#5B5873;\">The link works once and expires in {DescribeExpiry(expiresAtUtc)}.</p>",
            ctaLabel: "Choose a new password", ctaLink: resetLink,
            footerHtml: "Didn't ask for this? Ignore this email and your password stays the same.",
            kind: "edu-forgot-password", options);
        message.ExpiresAtUtc = expiresAtUtc;
        return message;
    }

    /// <summary>Tells an Edu user their password was changed.</summary>
    public static EmailMessage EduPasswordReset(string toEmail, string fullName, string signInLink, IOptions<EmailOptions> options) =>
        EduNotice(
            toEmail, fullName,
            subject: "Your AutVent Edu password was changed",
            eyebrow: "Password changed",
            heading: "Your password was changed",
            intro: "You can now sign in with your new password.",
            bodyHtml: "<p style=\"margin:0;font-size:15px;line-height:1.6;color:#5B5873;\">We also signed you out on every other device.</p>",
            ctaLabel: "Sign in", ctaLink: signInLink,
            footerHtml: "Wasn't you? Use Forgot password on the sign-in page straight away to take your account back.",
            kind: "edu-password-reset", options);

    private static string EduStepsHtml(IEnumerable<string> steps)
    {
        string[] tints = ["#FFD23F", "#B7E8D2", "#E9E3FF"];
        var rows = steps.Select((step, i) =>
            "<tr><td valign=\"top\" style=\"padding:9px 12px 9px 0;width:30px\">"
            + $"<span style=\"display:inline-block;width:26px;height:26px;border-radius:13px;background:{tints[i % tints.Length]};color:#17142B;font-family:'Manrope', Arial, Helvetica, sans-serif;font-size:13px;font-weight:800;line-height:26px;text-align:center\">"
            + (i + 1) + "</span></td>"
            + "<td style=\"padding:9px 0;font-family:'Manrope', Arial, Helvetica, sans-serif;font-size:15px;line-height:24px;color:#17142B\">"
            + Encode(step) + "</td></tr>");
        return "<table width=\"100%\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" role=\"presentation\"><tbody>"
               + string.Concat(rows) + "</tbody></table>";
    }

    public static EmailMessage ForgotPassword(
        string toEmail,
        string fullName,
        string resetLink,
        DateTime expiresAtUtc,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.ForgotPassword;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("ForgotPassword template alias is not configured.");
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = "Reset your password",
            TemplateAlias = templateAlias,
            Kind = "forgot-password",
            ExpiresAtUtc = expiresAtUtc,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = FirstNameOrFallback(fullName),
                ["resetLink"] = resetLink,
                ["expiresIn"] = DescribeExpiry(expiresAtUtc),
                ["year"] = expiresAtUtc.Year
            }
        };
    }

    public static EmailMessage StaffInvite(
        string toEmail,
        string fullName,
        string organizationName,
        string inviteLink,
        DateTime expiresAtUtc,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.StaffInvite;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("StaffInvite template alias is not configured.");
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = $"You're invited to join {organizationName} on AutVent",
            TemplateAlias = templateAlias,
            Kind = "staff-invite",
            ExpiresAtUtc = expiresAtUtc,
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = FirstNameOrFallback(fullName),
                ["organizationName"] = organizationName,
                ["inviteLink"] = inviteLink,
                ["expiresIn"] = DescribeExpiry(expiresAtUtc),
                ["year"] = expiresAtUtc.Year
            }
        };
    }

    /// <summary>First word of the name, or "there" so greetings never render as "Hi ,".</summary>
    private static string FirstNameOrFallback(string? fullName)
    {
        var first = fullName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(first) || first.Contains('@') ? "there" : first;
    }

    /// <summary>Human-readable time left, e.g. "30 minutes" or "7 days", for "This link expires in …".</summary>
    private static string DescribeExpiry(DateTime expiresAtUtc)
    {
        var left = expiresAtUtc - DateTime.UtcNow;
        if (left.TotalHours >= 23.5)
        {
            var days = (int)Math.Round(left.TotalDays);
            return days == 1 ? "1 day" : $"{days} days";
        }
        if (left.TotalMinutes >= 59.5)
        {
            var hours = (int)Math.Round(left.TotalHours);
            return hours == 1 ? "1 hour" : $"{hours} hours";
        }
        var minutes = Math.Max(1, (int)Math.Round(left.TotalMinutes));
        return minutes == 1 ? "1 minute" : $"{minutes} minutes";
    }

    public static EmailMessage MerchantCredentials(
        string toEmail,
        string fullName,
        string businessName,
        string temporaryPassword,
        string loginLink,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.MerchantCredentials;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("MerchantCredentials template alias is not configured.");
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = "Your AutVent merchant account is ready",
            TemplateAlias = templateAlias,
            Kind = "merchant-credentials",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = fullName.Split(' ')[0],
                ["businessName"] = businessName,
                ["emailAddress"] = toEmail,
                ["temporaryPassword"] = temporaryPassword,
                ["loginLink"] = loginLink,
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    public static EmailMessage OperatorInvite(
        string toEmail,
        string fullName,
        string roleName,
        string temporaryPassword,
        string loginLink,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.OperatorInvite;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("OperatorInvite template alias is not configured.");
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = "You're invited to AutVent Admin",
            TemplateAlias = templateAlias,
            Kind = "operator-invite",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = fullName.Split(' ')[0],
                ["roleName"] = roleName,
                ["emailAddress"] = toEmail,
                ["temporaryPassword"] = temporaryPassword,
                ["loginLink"] = loginLink,
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    /// <summary>
    /// A plain notice from AutVent (restrictions, new chat messages). Reuses the announcement
    /// template, which takes a title and an HTML body, so no new template has to be set up.
    /// </summary>
    public static EmailMessage AutVentNotice(
        string toEmail,
        string fullName,
        string subject,
        string title,
        IEnumerable<string> paragraphs,
        string? linkText,
        string? linkUrl,
        string kind,
        long? businessId,
        IOptions<EmailOptions> options)
    {
        var body = string.Join("<br /><br />", paragraphs.Select(p => Encode(p).Replace("\n", "<br />")));
        if (!string.IsNullOrWhiteSpace(linkText) && !string.IsNullOrWhiteSpace(linkUrl))
        {
            body += $"<br /><br /><a href=\"{Encode(linkUrl)}\">{Encode(linkText)}</a>";
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = subject,
            TemplateAlias = options.Value.Resend.Templates.OrgAnnouncement,
            Kind = kind,
            BusinessId = businessId,
            FromName = "AutVent",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = Encode(FirstNameOrFallback(fullName)),
                ["organizationName"] = "AutVent",
                ["title"] = Encode(title),
                ["bodyHtml"] = body,
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    public static EmailMessage ContactSupport(
        string supportEmail,
        string fullName,
        string fromEmail,
        string message,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.ContactSupport;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("ContactSupport template alias is not configured.");
        }

        return new EmailMessage
        {
            To = supportEmail,
            Subject = $"Support Request from {fullName}",
            TemplateAlias = templateAlias,
            Kind = "contact-support",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = fullName,
                ["fromEmail"] = fromEmail,
                ["message"] = message,
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    public static EmailMessage WaitlistConfirmation(
        string toEmail,
        string fullName,
        string websiteUrl,
        IOptions<EmailOptions> options)
    {
        var templateAlias = options.Value.Resend.Templates.WaitlistConfirmation;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("WaitlistConfirmation template alias is not configured.");
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = "You're on the waitlist!",
            TemplateAlias = templateAlias,
            Kind = "waitlist-confirmation",
            TemplateVariables = new Dictionary<string, object>
            {
                ["fullName"] = fullName.Split(' ')[0],
                ["websiteUrl"] = websiteUrl,
                ["year"] = DateTime.UtcNow.Year
            }
        };
    }

    public static EmailMessage InvoiceNotification(
        string toEmail,
        string customerName,
        string invoiceNumber,
        decimal totalAmount,
        DateTime dueDate,
        List<EmailAttachment>? attachments = null,
        IOptions<EmailOptions>? options = null)
    {
        var templateAlias = options?.Value.Resend.Templates.InvoiceNotification;

        if (string.IsNullOrWhiteSpace(templateAlias))
        {
            throw new InvalidOperationException("InvoiceNotification template alias is not configured.");
        }

        return new EmailMessage
        {
            To = toEmail,
            Subject = $"Invoice {invoiceNumber} - Payment",
            TemplateAlias = templateAlias,
            Kind = "invoice",
            TemplateVariables = new Dictionary<string, object>
            {
                ["customerName"] = customerName,
                ["invoiceNumber"] = invoiceNumber,
                ["totalAmount"] = totalAmount,
                ["dueDate"] = dueDate.ToString("yyyy-MM-dd"),
                ["year"] = DateTime.UtcNow.Year
            },
            Attachments = attachments
        };
    }
}
