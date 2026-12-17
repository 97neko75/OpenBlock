using OpenBlock.Mods;

namespace FieldNotes;

// Quick start: keep one short note per seed. No file paths or renderer dependencies.
public sealed class FieldNotes : IOpenBlockPlugin
{
    public string Name => "Field Notes";

    public void OnLoad(IOpenBlockModContext game)
    {
        if (game.RegisterBlock("ink","Ink Tile",0x35567A) is {} ink)
            game.RegisterRecipe("ink-tile","Ink Tile",ink,4,new ModIngredient(ModBlock.Stone,2),new ModIngredient(ModBlock.Leaves,1));
        string Read() => game.GetWorldData("note", "NO NOTE / TRY NOTE FIND SAND");
        string Note(string[] args)
        {
            if (args.Length == 0) return Read();
            string text = string.Join(" ",args);
            bool clear = text.Equals("clear",StringComparison.OrdinalIgnoreCase);
            if (!game.SetWorldData("note",clear ? null : text)) return "CANNOT SAVE NOTE";
            return clear ? "NOTE CLEARED" : "SAVED / " + text;
        }
        if (!game.RegisterCommand("note","[TEXT]  READ OR SAVE A NOTE / CLEAR TO ERASE",Note))
            throw new InvalidOperationException("Command /note is in use.");
        game.RegisterKey("F9",() => game.Notify(Read()));
    }
}
