using Game.Core.Story;

namespace Game.Application;

internal sealed class PaymentsQueries(GameSession session)
{
    [ExpressionFunction("offer_paid")]
    public bool Paid(string shop, string product) =>
        session.ContentRepository.GetShop(shop).Products.SingleOrDefault(x => x.Id == product)?.PaymentKey is { } key &&
        session.Profile.HasPayment(key);
}

internal sealed class PaymentCommands(GameSession session, IRuntimeHost host, StoryVariableMutationService variables)
{
    [StoryCommand("buy_offer")]
    public async ValueTask Buy(string shop, string product, string result,
        string prompt = "", string confirm = "", string cancel = "", CancellationToken cancellationToken = default)
    {
        using var request = session.Execution.BeginRequest("buy_offer",cancellationToken);
        var state = request.State;
        var profile = session.Profile;
        var offer = session.ShopService.Open(shop).Products.SingleOrDefault(x => x.ProductId == product);
        Dictionary<string,ExpressionValue> Fields(string status) => new()
        {
            [result] = ExpressionValue.FromString(status),
            [result+"_silver"] = ExpressionValue.FromNumber(status == "applied" ? offer!.Price!.Value : 0),
            [result+"_yuanbao"] = ExpressionValue.FromNumber(status == "applied" ? offer!.PremiumPrice!.Value : 0),
            [result+"_quantity"] = ExpressionValue.FromNumber(status == "applied" ? offer!.Definition.Reward.Quantity : 0)
        };
        void Finish(string status)
        {
            if (request.Complete(status)) variables.PublishReceipt(Fields(status));
        }
        variables.ValidateReceipt(Fields(""));
        if (offer?.Definition.PaymentKey is not { } key) { Finish("missing"); return; }
        if (profile.HasPayment(key)) { Finish("replayed"); return; }
        if (offer.RemainingClaims == 0) { Finish("limit"); return; }
        if (!profile.CanSpendYuanbao(offer.PremiumPrice!.Value) || !state.Currency.CanSpendSilver(offer.Price!.Value))
        { Finish("insufficient"); return; }
        var money = state.Currency;
        var silver = money.Revision;
        var gold = profile.YuanbaoRevision;
        long displayed = session.DisplayRevision;
        var choice = await request.WaitAsync(host.ChooseOptionAsync(TransactionPrompt.Create(
            session.Display, session.Display.Ui("narrative.offer", offer.CombinedPrice, offer.DisplayName),
            session.Display.Ui("narrative.buy"), prompt, confirm, cancel), request.Token));
        if (!request.IsCurrent) return;
        if (choice != 0) { Finish("cancelled"); return; }
        if (displayed != session.DisplayRevision || profile != session.Profile || state != session.State ||
            money != state.Currency || silver != state.Currency.Revision || gold != profile.YuanbaoRevision) { Finish("stale"); return; }
        variables.ValidateReceipt(Fields(""));
        Finish(session.ShopService.ConfirmOffer(shop, product, request.Ticket).Success ? "applied" : "rejected");
    }
}
