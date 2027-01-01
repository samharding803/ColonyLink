using System;
using ColonyLink;

foreach (var command in new[] { "draft", "move", "bill-remove", "rename", "work-set", "unknown" })
{
    SharedOrder.Validate(command, false);
    try { SharedOrder.Validate(command, true); }
    catch (ArgumentException) { continue; }
    throw new Exception("Accepted unsupported preview: " + command);
}
foreach (var command in new[] { "build", "build-area", "copy-area", "install", "floor", "designate", "harvest-nearest", "slaughter-set" })
    SharedOrder.Validate(command, true);
Console.WriteLine("20 preview policy checks passed.");
