using OpenBlock.Mods;

public sealed class FailedStart : IOpenBlockPlugin
{
    public string Name => "Intentional load failure";
    public void OnLoad(IOpenBlockModContext ctx)
    {
        ctx.RegisterKey("F12", () => { });
        ctx.RegisterCommand("failed","must disappear", _ => "incorrect");
        ctx.RegisterRecipe("test","must disappear",ModBlock.Boards,1,new ModIngredient(ModBlock.Log,1));
        throw new InvalidOperationException("fixture failure");
    }
}

public sealed class FailingCallback : IOpenBlockPlugin
{
    public string Name => "Intentional command failure";
    public void OnLoad(IOpenBlockModContext ctx) =>
        ctx.RegisterCommand("fail","throw", _ => throw new InvalidOperationException("fixture command exception"));
}

public sealed class HealthySibling : IOpenBlockPlugin
{
    public string Name => "Sibling";
    public void OnLoad(IOpenBlockModContext ctx)
    {
        ctx.RegisterCommand("alive","ping", _ => "alive");
        ctx.RegisterRecipe("keep","keep",ModBlock.Sand,1,new ModIngredient(ModBlock.Stone,1));
    }
}

public sealed class FeedbackLoop : IOpenBlockPlugin
{
    public string Name => "Reentrant changes";
    private IOpenBlockModContext _ctx = null!;
    public void OnLoad(IOpenBlockModContext ctx) => _ctx=ctx;
    public void OnBlockChanged(ModBlockChange change) =>
        _ctx.SetBlock(change.X,change.Y,change.Z,change.After==ModBlock.Stone ? ModBlock.Dirt : ModBlock.Stone);
}
