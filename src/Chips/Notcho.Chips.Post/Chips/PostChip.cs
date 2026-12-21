using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Post: one post written for several networks at once, with the people it mentions (kept in Settings ▸ Post).</summary>
public sealed class PostChip : NotchoChip
{
    public override string Id => "post";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(ClipboardLibrary.ChipId);
        chip.Services.AddPostChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<PostSettings>();
        chip.Tab((sp, host) =>
        {
            var notches = sp.GetRequiredService<INotches>();
            return new PostTab(sp.GetRequiredService<PostService>(), sp.GetRequiredService<PostEntry>().Show, () => notches.OpenSettings(PostPage.PageId), sp.GetRequiredService<PostTabLocalized>());
        }, t =>
        {
            t.Id = "Post";
            t.Symbol = "square.and.pencil";
            t.Name = sp => sp.GetRequiredService<PostChipLocalized>().Post;
            t.Keywords = sp => sp.GetRequiredService<PostChipLocalized>().PostKeywords;
            t.About = sp => sp.GetRequiredService<PostChipLocalized>().PostAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 6;
        });
        chip.SettingsPage<PostPage>();
        chip.Notch<PostNotch>();
    }
}

/// <summary>As Translation: while the post is typed in the panel, the tab follows in place and the panel stays open.</summary>
sealed class PostNotch(PostService post) : NotchBehaviour
{
    bool typed;

    public override void Attach(INotch notch) => this.On(h => post.Changed += h, h => post.Changed -= h, () =>
    {
        if (post.IsTyping)
        {
            this.typed = true;
            return;
        }
        notch.Rebuild("Post");
        if (this.typed && notch.IsOpen && !notch.IsPointerOver)
            notch.CloseSoon();
        this.typed = false;
    });

    public override bool HoldsOpen(INotch notch) => post.IsTyping;
}
