namespace TheDiscDb.UnitTests.DataImport;

using TheDiscDb.Data.Import.Pipeline;

public class ItemHandlerTests
{
    private sealed class Child(string key, string value)
    {
        public string Key { get; } = key;
        public string Value { get; set; } = value;
    }

    private sealed class Parent
    {
        public List<Child> Children { get; } = [];
    }

    private sealed class ChildHandler : ItemHandler<Child>
    {
        public override bool IsMatch(Child item1, Child item2) => item1.Key == item2.Key;
        public override void TryUpdate(Child fromDatabase, Child newValue) => fromDatabase.Value = newValue.Value;
    }

    private sealed class ParentHandler(bool removeMissingItems) : ItemHandler<Parent>
    {
        public override bool IsMatch(Parent item1, Parent item2) => true;
        public override void TryUpdate(Parent fromDatabase, Parent newValue) =>
            HandleList(fromDatabase.Children, newValue.Children, new ChildHandler(), removeMissingItems);
    }

    private static Parent Merge(Child[] existing, Child[] incoming, bool removeMissingItems = true)
    {
        var db = new Parent();
        db.Children.AddRange(existing);
        var update = new Parent();
        update.Children.AddRange(incoming);
        new ParentHandler(removeMissingItems).TryUpdate(db, update);
        return db;
    }

    [Test]
    public async Task HandleList_SameCountDifferentOrder_UpdatesByIdentity()
    {
        var a = new Child("a", "old-a");
        var b = new Child("b", "old-b");

        var db = Merge([a, b], [new Child("b", "new-b"), new Child("a", "new-a")]);

        await Assert.That(db.Children.Count).IsEqualTo(2);
        await Assert.That(a.Value).IsEqualTo("new-a");
        await Assert.That(b.Value).IsEqualTo("new-b");
    }

    [Test]
    public async Task HandleList_DuplicateKeys_MatchesEachExistingItemOnce()
    {
        var first = new Child("dup", "1");
        var second = new Child("dup", "2");
        var removed = new Child("gone", "x");

        var db = Merge([first, second, removed], [new Child("dup", "3"), new Child("dup", "4"), new Child("added", "y")]);

        await Assert.That(first.Value).IsEqualTo("3");
        await Assert.That(second.Value).IsEqualTo("4");
        await Assert.That(db.Children).DoesNotContain(removed);
        await Assert.That(db.Children.Select(c => c.Key)).IsEquivalentTo(["dup", "dup", "added"]);
    }

    [Test]
    public async Task HandleList_KeepMissingItems_AddsUnmatchedWithoutRemoving()
    {
        var kept = new Child("kept", "k");

        var db = Merge([kept], [new Child("new", "1"), new Child("new", "2")], removeMissingItems: false);

        await Assert.That(db.Children.Select(c => c.Value)).IsEquivalentTo(["k", "1", "2"]);
    }
}
