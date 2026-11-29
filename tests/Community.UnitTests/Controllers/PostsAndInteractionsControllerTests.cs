using Community.API.Controllers;
using Community.Application.Common.Models;
using Community.Application.DTOs;
using Community.Application.Features.Posts.Commands.CreatePost;
using Community.Application.Features.Posts.Commands.DeletePost;
using Community.Application.Features.Posts.Commands.TogglePostBookmark;
using Community.Application.Features.Posts.Commands.TogglePostLike;
using Community.Application.Features.Posts.Commands.UpdatePost;
using Community.Application.Features.Posts.Queries.GetDrafts;
using Community.Application.Features.Posts.Queries.GetPostById;
using Community.Application.Features.Posts.Queries.GetPosts;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Community.UnitTests.Controllers;

public class PostsAndInteractionsControllerTests
{
    private readonly Mock<ISender> _mediatorMock = new();

    private T AttachMediator<T>(T controller) where T : ControllerBase
    {
        var services = new ServiceCollection();
        services.AddSingleton(_mediatorMock.Object);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() }
        };
        return controller;
    }

    [Fact]
    public async Task Posts_GetAll_ReturnsOkWithPagedPosts()
    {
        var paged = PagedResponse<PostDto>.Create(new List<PostDto> { new() { Id = Guid.NewGuid(), Content = "Test Post" } }, 1, 10, 1);
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetPostsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<PagedResponse<PostDto>>.Success(paged));

        var controller = AttachMediator(new PostsController());
        var result = await controller.GetAll(new GetPostsQuery(), CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<ResponseModel<PagedResponse<PostDto>>>(ok.Value);
        Assert.True(body.IsSuccess);
        Assert.Single(body.Data!.Items);
    }

    [Fact]
    public async Task Posts_GetById_ReturnsOk()
    {
        var id = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.Is<GetPostByIdQuery>(q => q.Id == id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<PostDto>.Success(new PostDto { Id = id, Content = "Detail" }));

        var controller = AttachMediator(new PostsController());
        var result = await controller.Get(id, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<ResponseModel<PostDto>>(ok.Value);
        Assert.Equal(id, body.Data!.Id);
    }

    [Fact]
    public async Task Posts_Create_WhenSuccess_ReturnsCreatedAtAction()
    {
        var createdId = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreatePostCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<Guid>.Success(createdId));

        var controller = AttachMediator(new PostsController());
        var result = await controller.Create(new CreatePostCommand { Content = "# Technical Post\nContent" }, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var body = Assert.IsType<ResponseModel<Guid>>(created.Value);
        Assert.Equal(createdId, body.Data);
    }

    [Fact]
    public async Task Posts_Create_WhenFailed_ReturnsBadRequest()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreatePostCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<Guid>.Error("Validation failed"));

        var controller = AttachMediator(new PostsController());
        var result = await controller.Create(new CreatePostCommand { Content = "" }, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Posts_Update_And_Delete_ReturnOk()
    {
        var id = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.Is<UpdatePostCommand>(c => c.Id == id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<bool>.Success(true));
        _mediatorMock.Setup(m => m.Send(It.Is<DeletePostCommand>(c => c.Id == id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<bool>.Success(true));

        var controller = AttachMediator(new PostsController());

        var updateRes = await controller.Update(id, new UpdatePostCommand { Content = "Updated Body" }, CancellationToken.None);
        var deleteRes = await controller.Delete(id, CancellationToken.None);

        Assert.IsType<OkObjectResult>(updateRes.Result);
        Assert.IsType<OkObjectResult>(deleteRes.Result);
    }

    [Fact]
    public async Task Posts_ToggleLike_And_ToggleBookmark_ReturnOk()
    {
        var id = Guid.NewGuid();
        var folderId = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.Is<TogglePostLikeCommand>(c => c.PostId == id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<ToggleLikeResult>.Success(new ToggleLikeResult(id, true, 10)));
        _mediatorMock.Setup(m => m.Send(It.Is<TogglePostBookmarkCommand>(c => c.PostId == id && c.FolderId == folderId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<ToggleBookmarkResult>.Success(new ToggleBookmarkResult(id, true, 5)));

        var controller = AttachMediator(new PostsController());

        var likeRes = await controller.ToggleLike(id, CancellationToken.None);
        var bookmarkRes = await controller.ToggleBookmark(id, folderId, CancellationToken.None);

        Assert.IsType<OkObjectResult>(likeRes.Result);
        Assert.IsType<OkObjectResult>(bookmarkRes.Result);
    }

    [Fact]
    public async Task Posts_GetDrafts_ReturnsOk()
    {
        var paged = PagedResponse<PostDto>.Create(new List<PostDto>(), 1, 10, 0);
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetDraftPostsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<PagedResponse<PostDto>>.Success(paged));

        var controller = AttachMediator(new PostsController());
        var result = await controller.GetDrafts(new GetDraftPostsQuery(), CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
    }
}
