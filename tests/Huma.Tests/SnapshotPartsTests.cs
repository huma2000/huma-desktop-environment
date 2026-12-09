using System.Text.Json.Nodes;
using Huma.Core;

namespace Huma.Tests;

public class SnapshotPartsTests
{
    [Fact]
    public void Parts_are_kept_and_put_back_by_name_and_unknown_or_failing_ones_left_aside()
    {
        JsonNode? back = null;
        SnapshotParts.Register("test.kept", () => JsonValue.Create(5), node => back = node);
        SnapshotParts.Register("test.broken", () => throw new InvalidOperationException("save"), _ => throw new InvalidOperationException("restore"));
        try
        {
            var saved = SnapshotParts.SaveAll()!;
            Assert.Equal(5, saved["test.kept"].GetValue<int>());
            Assert.False(saved.ContainsKey("test.broken")); // logged, the rest kept

            saved["test.module-off"] = JsonValue.Create(1);
            saved["test.broken"] = JsonValue.Create(2);
            SnapshotParts.RestoreAll(saved); // neither stops the others
            Assert.Equal(5, back!.GetValue<int>());
            SnapshotParts.RestoreAll(null); // an older snapshot: nothing to do
        }
        finally
        {
            SnapshotParts.Unregister("test.kept");
            SnapshotParts.Unregister("test.broken");
        }
    }
}
