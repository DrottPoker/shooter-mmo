namespace Mmorpg.GameService.Items.Transactions;

// The one definition of the character that owns an item instance: the equipping character,
// the owner of its container, or the character that equips the Bag bound to its container.
// The item row must use the alias "item". Joins with OwningCharacterId name the owner of an
// item that is already found; IsOwnedBy finds the items of a character.
internal static class ItemOwnershipSql
{
    public const string Joins =
        """
        left join item_containers container on container.id = item.container_id
        left join item_instances source_bag
          on source_bag.id = container.bound_bag_item_instance_id
        """;

    public const string OwningCharacterId =
        """
        coalesce(
            item.equipped_character_id,
            container.owner_character_id,
            source_bag.equipped_character_id)
        """;

    // Starts at the character, so it reads that character's items through indexes. Comparing
    // OwningCharacterId with a character reads every item in the game. The argument is a trusted
    // SQL expression of the caller's own statement, never a user value.
    public static string IsOwnedBy(string characterIdExpression)
    {
        return $"""
            item.id in (
                select equipped.id
                from item_instances equipped
                where equipped.equipped_character_id = {characterIdExpression}
                union all
                select stored.id
                from item_containers owned
                join item_instances stored on stored.container_id = owned.id
                where owned.owner_character_id = {characterIdExpression}
                union all
                select packed.id
                from item_instances bag
                join item_containers contents on contents.bound_bag_item_instance_id = bag.id
                join item_instances packed on packed.container_id = contents.id
                where bag.equipped_character_id = {characterIdExpression})
            """;
    }
}
