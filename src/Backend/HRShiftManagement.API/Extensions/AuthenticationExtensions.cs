using System.Security.Claims;
using System.Text;
using HRShiftManagement.Domain.Enums;
using HRShiftManagement.Infrastructure.Configurations;
using HRShiftManagement.Infrastructure.Persistence.Context;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace HRShiftManagement.API.Extensions;

public static class AuthenticationExtensions
{
    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var jwtSection = configuration.GetSection(
            JwtOptions.SectionName);

        var jwtOptions =
            jwtSection.Get<JwtOptions>() ?? new JwtOptions();

        // ==========================================
        // 1. KIEM TRA CAU HINH JWT
        // ==========================================

        if (string.IsNullOrWhiteSpace(jwtOptions.SecretKey))
        {
            throw new InvalidOperationException(
                "JWT SecretKey is missing. " +
                "Please configure 'JwtSettings:SecretKey' " +
                "via User Secrets in Development " +
                "or 'JwtSettings__SecretKey' " +
                "in Production.");
        }

        if (Encoding.UTF8.GetByteCount(
                jwtOptions.SecretKey) < 32)
        {
            throw new InvalidOperationException(
                "JWT SecretKey must be at least " +
                "256 bits (32 bytes) long.");
        }

        if (string.IsNullOrWhiteSpace(jwtOptions.Issuer))
        {
            throw new InvalidOperationException(
                "JWT Issuer is missing. " +
                "Please configure 'JwtSettings:Issuer'.");
        }

        if (string.IsNullOrWhiteSpace(jwtOptions.Audience))
        {
            throw new InvalidOperationException(
                "JWT Audience is missing. " +
                "Please configure 'JwtSettings:Audience'.");
        }

        var signingKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(jwtOptions.SecretKey));

        services.Configure<JwtOptions>(jwtSection);

        // ==========================================
        // 2. CAU HINH AUTHENTICATION
        // ==========================================

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme =
                JwtBearerDefaults.AuthenticationScheme;

            options.DefaultChallengeScheme =
                JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.RequireHttpsMetadata = false;
            options.SaveToken = true;

            options.TokenValidationParameters =
                new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwtOptions.Issuer,

                    ValidateAudience = true,
                    ValidAudience = jwtOptions.Audience,

                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,

                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero
                };

            // ==========================================
            // 3. KIEM TRA TAI KHOAN KHI XAC THUC JWT
            // ==========================================

            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    // Token huy request cua trinh duyet.
                    var cancellationToken =
                        context.HttpContext.RequestAborted;

                    // FIX 1:
                    // Neu client da huy request, khong
                    // tiep tuc truy van SQL Server.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        context.NoResult();
                        return;
                    }

                    // Lay thong tin User tu JWT.
                    var userIdValue = context.Principal?
                        .FindFirst(
                            ClaimTypes.NameIdentifier)?.Value;

                    var tokenRole = context.Principal?
                        .FindFirst(ClaimTypes.Role)?.Value;

                    // Kiem tra ID va Role hop le.
                    if (!Guid.TryParse(
                            userIdValue,
                            out var userId) ||
                        string.IsNullOrWhiteSpace(tokenRole))
                    {
                        context.Fail(
                            "Invalid user identity or role in token.");
                        return;
                    }

                    try
                    {
                        // Lay DbContext tu Dependency Injection.
                        var dbContext =
                            context.HttpContext.RequestServices
                                .GetRequiredService<
                                    ApplicationDbContext>();

                        // Kiem tra tai khoan trong database.
                        var currentUser = await dbContext.Users
                            .AsNoTracking()
                            .Where(u => u.Id == userId)
                            .Select(u => new
                            {
                                u.Role,
                                u.Status
                            })
                            .FirstOrDefaultAsync(
                                cancellationToken);

                        // Kiem tra tai khoan con ton tai.
                        if (currentUser == null)
                        {
                            context.Fail(
                                "User does not exist.");
                            return;
                        }

                        // Kiem tra tai khoan dang hoat dong.
                        if (currentUser.Status != UserStatus.Active)
                        {
                            context.Fail(
                                "User account is not active.");
                            return;
                        }

                        // Kiem tra role JWT trung voi database.
                        if (!string.Equals(
                                tokenRole,
                                currentUser.Role.ToString(),
                                StringComparison.Ordinal))
                        {
                            context.Fail(
                                "User role has changed. " +
                                "Please log in again.");
                            return;
                        }

                        // Tai khoan hop le:
                        // Framework tiep tuc xac thuc JWT.
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        // FIX 2:
                        // HTTP request bi huy trong khi
                        // Entity Framework dang truy van.

                        // Khong coi request da huy
                        // la mot lan xac thuc thanh cong.
                        context.NoResult();
                        return;
                    }
                }
            };
        });

        return services;
    }
}
