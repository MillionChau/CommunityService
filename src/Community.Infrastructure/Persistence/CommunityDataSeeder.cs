using Community.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Community.Infrastructure.Persistence;

public static class CommunityDataSeeder
{
    public static async Task SeedAsync(CommunityDbContext context, ILogger logger)
    {
        try
        {
            // Author GUIDs khớp với IdentityDataSeeder
            var adminAuthorId = Guid.Parse("00000000-0000-0000-0000-000000000001");
            var devAuthorId = Guid.Parse("00000000-0000-0000-0000-000000000002");

            // 1. TechZones
            var tzDotnetId = Guid.Parse("a1111111-1111-1111-1111-111111111111");
            var tzPythonId = Guid.Parse("a2222222-2222-2222-2222-222222222222");
            var tzReactId = Guid.Parse("a3333333-3333-3333-3333-333333333333");
            var tzGolangId = Guid.Parse("a4444444-4444-4444-4444-444444444444");
            var tzDevopsId = Guid.Parse("a5555555-5555-5555-5555-555555555555");

            if (!await context.TechZones.AnyAsync())
            {
                logger.LogInformation("Seeding default TechZones...");
                var techZones = new List<TechZone>
                {
                    new()
                    {
                        Id = tzDotnetId,
                        Name = ".NET Core & C#",
                        Slug = "dotnet",
                        Description = "Hệ sinh thái .NET 10, ASP.NET Core, C# và kiến trúc Enterprise hiện đại",
                        IconUrl = "code",
                        ColorCode = "#512BD4",
                        Tags = "dotnet,csharp,aspnet,efcore",
                        DisplayOrder = 1,
                        Status = 1,
                        PostsCount = 1,
                        FollowersCount = 450,
                        CreatedDate = DateTime.UtcNow
                    },
                    new()
                    {
                        Id = tzPythonId,
                        Name = "Python & AI / Data",
                        Slug = "python-ai",
                        Description = "Trí tuệ nhân tạo, LLM, Machine Learning, FastAPI và PyTorch",
                        IconUrl = "cpu",
                        ColorCode = "#3776AB",
                        Tags = "python,fastapi,ai,llm,pytorch",
                        DisplayOrder = 2,
                        Status = 1,
                        PostsCount = 2,
                        FollowersCount = 520,
                        CreatedDate = DateTime.UtcNow
                    },
                    new()
                    {
                        Id = tzReactId,
                        Name = "TypeScript & React",
                        Slug = "typescript-react",
                        Description = "Frontend hiện đại, React 19, TypeScript, Next.js và Tailwind CSS",
                        IconUrl = "layout",
                        ColorCode = "#3178C6",
                        Tags = "react,typescript,nextjs,tailwind",
                        DisplayOrder = 3,
                        Status = 1,
                        PostsCount = 1,
                        FollowersCount = 380,
                        CreatedDate = DateTime.UtcNow
                    },
                    new()
                    {
                        Id = tzGolangId,
                        Name = "Go & Cloud Native",
                        Slug = "golang",
                        Description = "Golang, High Concurrency, Kubernetes, Microservices và gRPC",
                        IconUrl = "cloud",
                        ColorCode = "#00ADD8",
                        Tags = "golang,kubernetes,cloudnative,grpc",
                        DisplayOrder = 4,
                        Status = 1,
                        PostsCount = 0,
                        FollowersCount = 290,
                        CreatedDate = DateTime.UtcNow
                    },
                    new()
                    {
                        Id = tzDevopsId,
                        Name = "DevOps & Container",
                        Slug = "devops",
                        Description = "CI/CD, Docker, GitHub Actions, Helm, Monitoring và Security",
                        IconUrl = "terminal",
                        ColorCode = "#2496ED",
                        Tags = "docker,devops,cicd,linux",
                        DisplayOrder = 5,
                        Status = 1,
                        PostsCount = 1,
                        FollowersCount = 310,
                        CreatedDate = DateTime.UtcNow
                    }
                };

                await context.TechZones.AddRangeAsync(techZones);
                await context.SaveChangesAsync();
            }
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error while seeding default Community data.");
        }
    }
}
