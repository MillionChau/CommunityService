using System.Linq.Expressions;
using AutoMapper;
using Community.Application.Features.Posts.Queries.GetPosts;
using Community.Application.Interfaces;
using Community.Application.Common.Models;
using Community.Domain.Contracts;
using Community.Domain.Entities;
using Community.Domain.Enums;
using Community.UnitTests.TestFixtures;
using Moq;
using Xunit;

namespace Community.UnitTests.Features.Posts;

/// <summary>
/// Unit test UC-10 -> UC-13 (bảng tin có phân trang/tìm kiếm/lọc):
/// mặc định chỉ hiện Published, tìm kiếm theo keyword, Admin được lọc trạng thái,
/// điền IsLikedByViewer/IsBookmarkedByViewer theo JWT của người xem.
/// </summary>
public class GetPostsQueryHandlerTests
{
    private readonly TestFixture _f = new();

    private GetPostsQueryHandler BuildHandler()
    {
        // Default: like/bookmark rỗng (EF InMemory async provider) - từng test tự setup PostRepository data
        _f.PostLikeRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<PostLike, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<PostLike, bool>>? expr, CancellationToken _) =>
                expr == null ? _f.ToEmptyAsyncQueryable<PostLike>() : _f.ToEmptyAsyncQueryable<PostLike>().Where(expr));

        _f.PostBookmarkRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<PostBookmark, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<PostBookmark, bool>>? expr, CancellationToken _) =>
                expr == null ? _f.ToEmptyAsyncQueryable<PostBookmark>() : _f.ToEmptyAsyncQueryable<PostBookmark>().Where(expr));

        _f.TechZoneRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<TechZone, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<TechZone, bool>>? expr, CancellationToken _) =>
                expr == null ? _f.ToEmptyAsyncQueryable<TechZone>() : _f.ToEmptyAsyncQueryable<TechZone>().Where(expr));

        return new GetPostsQueryHandler(
            _f.PostRepository.Object, _f.TechZoneRepository.Object, _f.PostLikeRepository.Object, _f.PostBookmarkRepository.Object,
            _f.Mapper, _f.CurrentUser.Object);
    }

    [Fact]
    public async Task Handle_ByDefault_ShouldReturnOnlyPublishedPosts()
    {
        // Arrange - 2 bài published + 1 hidden + 1 draft
        var published = new List<Post>
        {
            TestFixture.CreatePost(status: (int)ContentStatus.Published),
            TestFixture.CreatePost(status: (int)ContentStatus.Published)
        };
        var all = _f.ToAsyncQueryable(new List<Post>
        {
            published[0], published[1],
            TestFixture.CreatePost(status: (int)ContentStatus.Hidden),
            TestFixture.CreatePost(status: (int)ContentStatus.Draft)
        });

        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        _f.Logout(); // Guest cũng xem được bảng tin public
        var handler = BuildHandler();

        // Act
        var result = await handler.Handle(new GetPostsQuery { Page = 1, PageSize = 10 }, CancellationToken.None);

        // Assert - chỉ 2 bài Published xuất hiện
        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Data!.TotalCount);
        Assert.Equal(2, result.Data.Items.Count());
    }

    [Fact]
    public async Task Handle_WithSearch_ShouldFilterByKeyword()
    {
        // Arrange
        var all = _f.ToAsyncQueryable(new List<Post>
        {
            TestFixture.CreatePost(content: "Hướng dẫn setup React cho developer"),
            TestFixture.CreatePost(content: "Chia sẻ kinh nghiệm phỏng vấn"),
            TestFixture.CreatePost(content: "React vs Vue so sánh")
        });

        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        _f.Logout();
        var handler = BuildHandler();

        // Act
        var result = await handler.Handle(new GetPostsQuery { Page = 1, PageSize = 10, Search = "react" }, CancellationToken.None);

        // Assert - FR-12: tìm kiếm không phân biệt hoa thường, 2 bài khớp
        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Data!.TotalCount);
        Assert.All(result.Data.Items, p => Assert.Contains("react", p.Content!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Handle_NonAdminRequestingHiddenStatus_ShouldBeForcedToPublished()
    {
        // Arrange - user thường cố lọc bài Hidden phải bị ép về Published
        var all = _f.ToAsyncQueryable(new List<Post>
        {
            TestFixture.CreatePost(status: (int)ContentStatus.Published),
            TestFixture.CreatePost(status: (int)ContentStatus.Hidden)
        });

        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        _f.LoginAs(Guid.NewGuid(), "user", isAdmin: false);
        var handler = BuildHandler();

        // Act
        var result = await handler.Handle(
            new GetPostsQuery { Page = 1, PageSize = 10, Status = (int)ContentStatus.Hidden }, CancellationToken.None);

        // Assert - bị ép về Published nên chỉ thấy 1 bài published
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Items);
        Assert.Equal((int)ContentStatus.Published, 1); // sanity: enum value
    }

    [Fact]
    public async Task Handle_AdminRequestingHiddenStatus_ShouldSeeHiddenPosts()
    {
        // Arrange - Admin lọc Hidden -> thấy đúng bài ẩn
        var hiddenPost = TestFixture.CreatePost(status: (int)ContentStatus.Hidden);
        var all = _f.ToAsyncQueryable(new List<Post>
        {
            TestFixture.CreatePost(status: (int)ContentStatus.Published),
            hiddenPost
        });

        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        _f.LoginAs(Guid.NewGuid(), "admin", isAdmin: true);
        var handler = BuildHandler();

        // Act
        var result = await handler.Handle(
            new GetPostsQuery { Page = 1, PageSize = 10, Status = (int)ContentStatus.Hidden }, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Items);
        Assert.Equal(hiddenPost.Id, result.Data.Items.First().Id);
    }

    [Fact]
    public async Task Handle_WithLoggedInViewer_ShouldFillViewerFlags()
    {
        // Arrange - viewer đã like 1 bài và bookmark 1 bài trong trang
        var viewerId = Guid.NewGuid();
        var postA = TestFixture.CreatePost(status: (int)ContentStatus.Published);
        var postB = TestFixture.CreatePost(status: (int)ContentStatus.Published);
        var all = _f.ToAsyncQueryable(new List<Post> { postA, postB });

        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        var likes = _f.ToAsyncQueryable(new List<PostLike> { new() { Id = Guid.NewGuid(), PostId = postA.Id, UserId = viewerId } });
        _f.PostLikeRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<PostLike, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<PostLike, bool>>? expr, CancellationToken _) =>
                expr == null ? likes : likes.Where(expr));

        var bookmarks = _f.ToAsyncQueryable(new List<PostBookmark> { new() { Id = Guid.NewGuid(), PostId = postB.Id, UserId = viewerId } });
        _f.PostBookmarkRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<PostBookmark, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<PostBookmark, bool>>? expr, CancellationToken _) =>
                expr == null ? bookmarks : bookmarks.Where(expr));

        _f.LoginAs(viewerId, "viewer");
        // Dựng handler trực tiếp - likes/bookmarks đã setup riêng, KHÔNG gọi BuildHandler (sẽ đè empty)
        var handler = new GetPostsQueryHandler(
            _f.PostRepository.Object, _f.TechZoneRepository.Object, _f.PostLikeRepository.Object, _f.PostBookmarkRepository.Object,
            _f.Mapper, _f.CurrentUser.Object);

        // Act
        var result = await handler.Handle(new GetPostsQuery { Page = 1, PageSize = 10 }, CancellationToken.None);

        // Assert
        var items = result.Data!.Items.ToList();
        Assert.True(items.First(p => p.Id == postA.Id).IsLikedByViewer);
        Assert.False(items.First(p => p.Id == postA.Id).IsBookmarkedByViewer);
        Assert.True(items.First(p => p.Id == postB.Id).IsBookmarkedByViewer);
        Assert.False(items.First(p => p.Id == postB.Id).IsLikedByViewer);
    }

    [Fact]
    public async Task Handle_Pagination_ShouldReturnCorrectPage()
    {
        // Arrange - 25 bài, lấy trang 3 với pageSize 10 -> còn 5 bài
        var all = _f.ToAsyncQueryable(Enumerable.Range(0, 25)
            .Select(_ => TestFixture.CreatePost(status: (int)ContentStatus.Published))
            .ToList());

        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        _f.Logout();
        var handler = BuildHandler();

        // Act
        var result = await handler.Handle(new GetPostsQuery { Page = 3, PageSize = 10 }, CancellationToken.None);

        // Assert
        Assert.Equal(25, result.Data!.TotalCount);
        Assert.Equal(5, result.Data.Items.Count());
        Assert.Equal(3, result.Data.TotalPages);
    }

    [Fact]
    public async Task Handle_FilterByTechZone_ShouldReturnOnlyPostsInZone()
    {
        // Arrange (UC-13, UC-14)
        var zoneId = Guid.NewGuid();
        var postInZone = TestFixture.CreatePost(status: (int)ContentStatus.Published);
        postInZone.TechZoneId = zoneId;
        var postOther = TestFixture.CreatePost(status: (int)ContentStatus.Published);
        postOther.TechZoneId = Guid.NewGuid();

        var all = _f.ToAsyncQueryable(new List<Post> { postInZone, postOther });
        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        var zone = new TechZone { Id = zoneId, Name = ".NET", Slug = "dotnet", Status = 1 };
        _f.TechZoneRepository
            .Setup(r => r.GetBySlugAsync("dotnet", It.IsAny<CancellationToken>()))
            .ReturnsAsync(zone);

        var handler = BuildHandler();

        // Act
        var result = await handler.Handle(new GetPostsQuery { Page = 1, PageSize = 10, TechZoneSlug = "dotnet" }, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Items);
        Assert.Equal(postInZone.Id, result.Data.Items.First().Id);
    }

    [Fact]
    public async Task Handle_FilterByTag_ShouldReturnMatchingPosts()
    {
        // Arrange (UC-13)
        var postA = TestFixture.CreatePost(status: (int)ContentStatus.Published);
        postA.Tags = "csharp,aspnet,dotnet";
        var postB = TestFixture.CreatePost(status: (int)ContentStatus.Published);
        postB.Tags = "python,fastapi";

        var all = _f.ToAsyncQueryable(new List<Post> { postA, postB });
        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        var handler = BuildHandler();

        // Act
        var result = await handler.Handle(new GetPostsQuery { Page = 1, PageSize = 10, Tag = "csharp" }, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Items);
        Assert.Equal(postA.Id, result.Data.Items.First().Id);
    }

    [Fact]
    public async Task Handle_WhenAuthenticated_ShouldExcludeOwnPostsByDefault()
    {
        // Arrange
        var myUserId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        var myPost = TestFixture.CreatePost(authorId: myUserId, status: (int)ContentStatus.Published, content: "Bài viết của chính tôi");
        var otherPost = TestFixture.CreatePost(authorId: otherUserId, status: (int)ContentStatus.Published, content: "Bài viết của người khác");

        var all = _f.ToAsyncQueryable(new List<Post> { myPost, otherPost });
        _f.PostRepository
            .Setup(r => r.GetByExpression(It.IsAny<Expression<Func<Post, bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Expression<Func<Post, bool>>? expr, CancellationToken _) =>
                expr == null ? all : all.Where(expr));

        _f.LoginAs(myUserId, "myself", isAdmin: false);
        var handler = BuildHandler();

        // Act - duyệt Bảng tin Newsfeed (không truyền AuthorId cụ thể)
        var result = await handler.Handle(new GetPostsQuery { Page = 1, PageSize = 10 }, CancellationToken.None);

        // Assert - Bài viết của chính mình phải bị ẩn, chỉ thấy bài của người khác
        Assert.True(result.IsSuccess);
        Assert.Single(result.Data!.Items);
        Assert.Equal(otherPost.Id, result.Data.Items.First().Id);
        Assert.DoesNotContain(result.Data.Items, p => p.AuthorId == myUserId);
    }
}
