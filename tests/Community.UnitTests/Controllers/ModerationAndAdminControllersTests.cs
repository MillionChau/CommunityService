using Community.API.Controllers;
using Community.Application.Common.Models;
using Community.Application.DTOs;
using Community.Application.Features.Comments.Commands.CreateComment;
using Community.Application.Features.Comments.Queries.GetCommentsByPost;
using Community.Application.Features.PostReport.Commands.CreatePostReport;
using Community.Application.Features.PostReport.Commands.ReviewPostReport;
using Community.Application.Features.PostReport.Queries.GetPendingReports;
using Community.Application.Features.Posts.Commands.HidePost;
using Community.Application.Features.Posts.Commands.RestorePost;
using Community.Application.Features.Posts.Queries.GetAdminPosts;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Community.UnitTests.Controllers;

public class ModerationAndAdminControllersTests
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
    public async Task Comment_GetByPost_WithoutPostId_ReturnsBadRequest()
    {
        var controller = AttachMediator(new CommentController());
        var result = await controller.GetByPost(null, null, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Comment_GetByPost_WithPostId_ReturnsOk()
    {
        var postId = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.Is<GetCommentsByPostQuery>(q => q.PostId == postId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<IEnumerable<CommentDto>>.Success(Array.Empty<CommentDto>()));

        var controller = AttachMediator(new CommentController());
        var result = await controller.GetByPost(postId, null, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [Fact]
    public async Task Comment_Create_WhenFailed_ReturnsBadRequest()
    {
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreateCommentCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<CommentDto>.Error("Blocked"));

        var controller = AttachMediator(new CommentController());
        var result = await controller.Create(new CreateCommentCommand { PostId = Guid.NewGuid(), Content = "spam" }, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task PostReports_Create_GetPending_And_Review_ReturnOk()
    {
        var reportId = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.IsAny<CreatePostReportCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<PostReportDto>.Success(new PostReportDto { Id = reportId }));
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetPendingReportsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<PagedResponse<PostReportDto>>.Success(PagedResponse<PostReportDto>.Create(new List<PostReportDto>(), 1, 10, 0)));
        _mediatorMock.Setup(m => m.Send(It.Is<ReviewPostReportCommand>(c => c.ReportId == reportId && c.Approve), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<bool>.Success(true));

        var controller = AttachMediator(new PostReportsController());

        var createRes = await controller.Create(new CreatePostReportCommand { PostId = Guid.NewGuid(), Reason = "Spam" }, CancellationToken.None);
        var pendingRes = await controller.GetPending(new GetPendingReportsQuery(), CancellationToken.None);
        var reviewRes = await controller.Review(reportId, new PostReportsController.ReviewRequest(true, "Confirmed spam"), CancellationToken.None);

        Assert.IsType<OkObjectResult>(createRes.Result);
        Assert.IsType<OkObjectResult>(pendingRes.Result);
        Assert.IsType<OkObjectResult>(reviewRes.Result);
    }

    [Fact]
    public async Task AdminPosts_GetAll_Hide_And_Restore_ReturnOk()
    {
        var postId = Guid.NewGuid();
        _mediatorMock.Setup(m => m.Send(It.IsAny<GetAdminPostsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<PagedResponse<PostDto>>.Success(PagedResponse<PostDto>.Create(new List<PostDto>(), 1, 10, 0)));
        _mediatorMock.Setup(m => m.Send(It.Is<HidePostCommand>(c => c.Id == postId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<bool>.Success(true));
        _mediatorMock.Setup(m => m.Send(It.Is<RestorePostCommand>(c => c.Id == postId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ResponseModel<bool>.Success(true));

        var controller = AttachMediator(new AdminPostsController());

        var allRes = await controller.GetAll(new GetAdminPostsQuery(), CancellationToken.None);
        var hideRes = await controller.Hide(postId, new AdminPostsController.HidePostRequest("Toxic"), CancellationToken.None);
        var restoreRes = await controller.Restore(postId, CancellationToken.None);

        Assert.IsType<OkObjectResult>(allRes.Result);
        Assert.IsType<OkObjectResult>(hideRes.Result);
        Assert.IsType<OkObjectResult>(restoreRes.Result);
    }
}
