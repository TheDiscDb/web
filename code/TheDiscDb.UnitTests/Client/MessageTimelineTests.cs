using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using TheDiscDb.Client.Contributions;
using TheDiscDb.Client.Controls;
using TheDiscDb.Client.Pages.Contribute;

namespace TheDiscDb.UnitTests.Client;

public class MessageTimelineTests
{
    [Test]
    public async Task Conversation_AuthenticationChange_RefreshesViewerAndReloadsSameThread()
    {
        using var conversation = new TestConversation();
        var admin = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
            new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, "admin"),
                new Claim(ClaimTypes.Role, "Administrator")], "test"))));
        await conversation.SetAuthenticationAsync(admin);
        await Assert.That(conversation.IsAdmin).IsTrue();
        await Assert.That(conversation.ViewerId).IsEqualTo("admin");
        await Assert.That(conversation.LoadCount).IsEqualTo(1);

        await conversation.SetAuthenticationAsync(admin);
        await Assert.That(conversation.LoadCount).IsEqualTo(1);

        await conversation.SetAuthenticationAsync(Task.FromResult(new AuthenticationState(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "owner")], "test")))));
        await Assert.That(conversation.IsAdmin).IsFalse();
        await Assert.That(conversation.ViewerId).IsEqualTo("owner");
        await Assert.That(conversation.LoadCount).IsEqualTo(2);
    }

    [Test]
    public async Task SenderLabels_DistinguishContributorAndOtherAdminsFromViewer()
    {
        var message = new ConversationMessage(1, "owner", "", "Reply", false, DateTimeOffset.UtcNow, UserMessageType.UserMessage);
        await Assert.That(MessageTimeline.GetSenderLabel(message, "admin-a")).IsEqualTo("Contributor");
        await Assert.That(MessageTimeline.GetSenderLabel(message with { FromUserId = "admin-b", Type = UserMessageType.AdminMessage }, "admin-a")).IsEqualTo("Admin");
        await Assert.That(MessageTimeline.GetSenderLabel(message with { FromUserId = "admin-a", Type = UserMessageType.AdminMessage }, "admin-a")).IsEqualTo("You");
    }

    private sealed class TestConversation : MessageConversationBase
    {
        public bool IsAdmin => this.isAdmin;
        public string? ViewerId => this.viewerId;
        public int LoadCount { get; private set; }
        protected override string ThreadId => "same-thread";
        protected override (string Text, string Url)[] Breadcrumbs => [];

        public Task SetAuthenticationAsync(Task<AuthenticationState> state)
        {
            this.AuthenticationState = state;
            return this.OnParametersSetAsync();
        }

        protected override Task<MessagePage> GetPage(string threadId, string? after, CancellationToken cancellationToken)
        {
            this.LoadCount++;
            return Task.FromResult(new MessagePage([], false, null, this.viewerId));
        }

        protected override Task<string?> Send(string threadId, string message, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);

        protected override Task<bool> Acknowledge(string threadId, int[] messageIds, CancellationToken cancellationToken)
            => Task.FromResult(true);
    }
}