using Community.Application.Common.Helpers;
using Community.Application.Common.Models;
using Community.Application.Interfaces;
using Community.Domain.Contracts;
using Community.Domain.Entities;
using Community.Domain.Enums;
using Community.Domain.Interfaces;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Community.Application.Features.Posts.Commands.CreatePost;

public record CreatePostCommand : IRequest<ResponseModel<Guid>>
{
    public string? Content { get; init; }
    public Guid? AuthorId { get; init; }
    /// <summary>
    /// Cờ lưu nháp bài viết (UC-18). Mặc định false (đăng bài công khai).
    /// </summary>
    public bool IsDraft { get; init; } = false;
    /// <summary>TechZone liên kết (UC-14). Null = không gán.</summary>
    public Guid? TechZoneId { get; init; }
    /// <summary>Tag công nghệ (UC-13). Ví dụ: "dotnet,csharp".</summary>
    public string? Tags { get; init; }
}

public class CreatePostCommandValidator : AbstractValidator<CreatePostCommand>
{
    public CreatePostCommandValidator()
    {
        // Khi đăng bài công khai (IsDraft = false), Content bắt buộc không được rỗng
        RuleFor(v => v.Content)
            .NotEmpty()
            .When(v => !v.IsDraft)
            .WithMessage("Content is required when publishing a post.");

        RuleFor(v => v.Content)
            .MaximumLength(ContentLimits.PostContentMaxLength)
            .WithMessage($"Content must not exceed {ContentLimits.PostContentMaxLength} characters.");

        RuleFor(v => v.Tags)
            .MaximumLength(500)
            .WithMessage("Tags must not exceed 500 characters.");
    }
}

/// <summary>
/// Đăng bài viết mới (FR-15 / UC-15) hoặc Lưu bản nháp (UC-18).
/// Khi IsDraft = true: lưu bài viết ở trạng thái Draft, bỏ qua kiểm duyệt AI và không phát SignalR feed.
/// Khi IsDraft = false: nội dung được kiểm duyệt bởi IContentModerationService (QualityService):
/// hợp lệ -> Published, vi phạm -> Hidden (FLAGGED, chờ Admin xử lý).
/// AuthorId luôn lấy từ JWT.
/// </summary>
public class CreatePostCommandHandler : IRequestHandler<CreatePostCommand, ResponseModel<Guid>>
{
    private readonly IPostRepository _postRepository;
    private readonly ITechZoneRepository? _techZoneRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly IContentModerationService _moderation;
    private readonly IRealTimeNotifier _notifier;
    private readonly IEventPublisher? _eventPublisher;
    private readonly ICacheService? _cacheService;
    private readonly IReputationService? _reputationService;
    private readonly INotificationClient? _notificationClient;
    private readonly IUserReputationRepository? _userReputationRepository;

    public CreatePostCommandHandler(
        IPostRepository postRepository,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        IContentModerationService moderation,
        IRealTimeNotifier notifier,
        ITechZoneRepository? techZoneRepository = null,
        IEventPublisher? eventPublisher = null,
        ICacheService? cacheService = null,
        IReputationService? reputationService = null,
        INotificationClient? notificationClient = null,
        IUserReputationRepository? userReputationRepository = null)
    {
        _postRepository = postRepository;
        _techZoneRepository = techZoneRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _moderation = moderation;
        _notifier = notifier;
        _eventPublisher = eventPublisher;
        _cacheService = cacheService;
        _reputationService = reputationService;
        _notificationClient = notificationClient;
        _userReputationRepository = userReputationRepository;
    }

    public async Task<ResponseModel<Guid>> Handle(CreatePostCommand request, CancellationToken cancellationToken)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId is null)
            throw new UnauthorizedAccessException("Authentication is required.");

        // AuthorId luôn lấy từ JWT token (không tin body - tránh đăng bài hộ người khác)
        var authorId = _currentUser.UserId.Value;

        // SPEC-REP: Kiểm tra quyền hạn đăng bài theo điểm tín nhiệm TSS & Chế tài xử phạt
        if (_reputationService != null)
        {
            var rep = await _reputationService.GetUserReputationAsync(authorId, cancellationToken);
            if (!rep.CanPost)
            {
                throw new InvalidOperationException($"Tài khoản của bạn đang bị giới hạn đăng bài do vi phạm tiêu chuẩn cộng đồng (Chế tài: {rep.SanctionReason ?? "Hạn chế tương tác"}).");
            }
        }

        var content = request.Content ?? string.Empty;

        // UC-18: Xử lý lưu bản nháp
        if (request.IsDraft)
        {
            var draftPost = new Post
            {
                Id = Guid.NewGuid(),
                Content = content,
                AuthorId = authorId,
                TechZoneId = request.TechZoneId,
                Tags = request.Tags?.Trim(),
                Status = (int)ContentStatus.Draft,
                LikesCount = 0,
                CommentsCount = 0,
                SharesCount = 0,
                ViewsCount = 0
            };

            await _postRepository.AddAsync(draftPost, cancellationToken);
            await _unitOfWork.SaveAsync(cancellationToken);

            // Bản nháp là riêng tư của tác giả: KHÔNG phát SignalR ra public feed
            return ResponseModel<Guid>.Success(draftPost.Id, "Draft saved successfully.");
        }

        // Kiểm duyệt nội dung tự động (UC-15: Quality Service kiểm duyệt trước khi hiển thị)
        var moderation = await _moderation.CheckAsync(content, cancellationToken);
        var isFlagged = !moderation.IsValid;
        if (isFlagged)
        {
            Console.WriteLine(
                $"[QUALITY_ABUSE] user=@{_currentUser.UserName ?? "unknown"} authorId={authorId} type=post toxicity={moderation.Toxicity} score={moderation.QualityScore} reason={moderation.Reason ?? "Flagged"}");
        }
        var status = isFlagged ? (int)ContentStatus.Hidden : (int)ContentStatus.Published;
        var isApproved = isFlagged ? 0 : 1;

        var post = new Post
        {
            Id = Guid.NewGuid(),
            Content = content,
            AuthorId = authorId,
            TechZoneId = request.TechZoneId,
            Tags = request.Tags?.Trim(),
            Status = status,
            IsApproved = isApproved,
            LikesCount = 0,
            CommentsCount = 0,
            SharesCount = 0,
            ViewsCount = 0
        };

        if (!isFlagged && request.TechZoneId.HasValue && _techZoneRepository != null)
        {
            var zone = await _techZoneRepository.GetByIdAsync(request.TechZoneId.Value, cancellationToken);
            if (zone != null)
            {
                zone.PostsCount += 1;
                await _techZoneRepository.UpdateAsync(zone, cancellationToken);
            }
        }

        await _postRepository.AddAsync(post, cancellationToken);
        await _unitOfWork.SaveAsync(cancellationToken);

        // Redis cache invalidation for posts feed
        if (_cacheService != null)
        {
            await _cacheService.RemoveByPrefixAsync("cache:posts:", cancellationToken);
            await _cacheService.RemoveByPrefixAsync("feed:", cancellationToken);
        }

        // RabbitMQ: Publish PostCreatedEvent to devradar.events (routing key post.created)
        if (_eventPublisher != null)
        {
            await _eventPublisher.PublishAsync("post.created", new
            {
                postId = post.Id,
                authorId = post.AuthorId,
                content = post.Content,
                tags = post.Tags,
                techZoneId = post.TechZoneId,
                isFlagged = isFlagged,
                status = post.Status,
                createdDate = post.CreatedDate
            }, cancellationToken);
        }

        if (isFlagged)
        {
            // Trừ điểm do nội dung vi phạm tiêu chuẩn cộng đồng (-30 PRP, -15 TSS)
            if (_reputationService != null)
            {
                await _reputationService.DeductPointsAsync(
                    authorId,
                    "POST_FLAGGED_AI",
                    pointsPenalty: 30,
                    tssPenalty: 15,
                    sourceId: post.Id,
                    reason: "Nội dung bài viết vi phạm tiêu chuẩn cộng đồng (Hệ thống AI kiểm duyệt)",
                    cancellationToken);
            }

            // Thông báo tới người dùng bài viết đã bị ẩn do vi phạm tiêu chuẩn cộng đồng
            if (_notificationClient != null)
            {
                var reasonDetail = !string.IsNullOrWhiteSpace(moderation.Reason)
                    ? $": {moderation.Reason}"
                    : " (nội dung vi phạm tiêu chuẩn cộng đồng).";
                await _notificationClient.SendAsync(new NotificationOutbound
                {
                    RecipientId = authorId,
                    Type = NotificationTypes.PostHidden,
                    Content = $"Bài viết của bạn đã bị ẩn do vi phạm tiêu chuẩn cộng đồng{reasonDetail}",
                    LinkUrl = $"/posts/{post.Id}",
                    RelatedEntityId = post.Id,
                    RelatedPostId = post.Id
                }, cancellationToken);
            }

            return ResponseModel<Guid>.Success(post.Id, "Post created but flagged for review.");
        }

        // SPEC-REP: Đăng bài viết hợp lệ thành công (+20 PRP, +20 PCS)
        if (_reputationService != null)
        {
            await _reputationService.AddPointsAsync(
                authorId,
                "POST_CREATED",
                pointsDelta: 20,
                tssDelta: 0,
                sourceId: post.Id,
                reason: "Đăng bài viết mới vào cộng đồng",
                cancellationToken);
        }

        // Lấy thông tin tác giả và cấp bậc uy tín để đính kèm payload Realtime
        string? authorUsername = null;
        string? authorAvatarUrl = null;
        int authorReputationPoints = 0;
        string authorTierTitle = "Code Initiate";
        string authorTierBadge = "🌱 Tân thủ";

        if (_userReputationRepository != null)
        {
            var rep = await _userReputationRepository
                .GetByExpression(r => r.UserId == authorId, cancellationToken)
                .FirstOrDefaultAsync(cancellationToken);
            if (rep != null)
            {
                authorUsername = rep.Username;
                authorAvatarUrl = rep.AvatarUrl;
                authorReputationPoints = rep.PermanentReputationPoints;
                authorTierTitle = rep.TierTitle ?? "Code Initiate";
                authorTierBadge = ReputationTierHelper.GetTierBadge(rep.PermanentReputationPoints);
            }
        }

        string? techZoneName = null;
        string? techZoneSlug = null;
        if (post.TechZoneId.HasValue && _techZoneRepository != null)
        {
            var zone = await _techZoneRepository.GetByIdAsync(post.TechZoneId.Value, cancellationToken);
            if (zone != null)
            {
                techZoneName = zone.Name;
                techZoneSlug = zone.Slug;
            }
        }

        // Realtime: đẩy bài mới lên mọi client đang xem bảng tin (Feed Group)
        await _notifier.NotifyFeedAsync("post-created", new
        {
            id = post.Id,
            postId = post.Id,
            authorId = post.AuthorId,
            authorUsername = authorUsername,
            authorName = authorUsername,
            authorAvatarUrl = authorAvatarUrl,
            authorReputationPoints = authorReputationPoints,
            authorTierTitle = authorTierTitle,
            authorTierBadge = authorTierBadge,
            techZoneId = post.TechZoneId,
            techZoneName = techZoneName,
            techZoneSlug = techZoneSlug,
            tags = post.Tags,
            content = post.Content,
            status = post.Status,
            isApproved = post.IsApproved,
            likesCount = post.LikesCount,
            commentsCount = post.CommentsCount,
            sharesCount = post.SharesCount,
            bookmarksCount = post.BookmarksCount,
            viewsCount = post.ViewsCount,
            createdDate = post.CreatedDate
        }, cancellationToken);

        return ResponseModel<Guid>.Success(post.Id, "Post created successfully.");
    }
}
