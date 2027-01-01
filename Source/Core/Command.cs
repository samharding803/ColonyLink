using System;

namespace ColonyLink
{
    // Marks a method as a command. Access is Read or Act; Menu commands also work from the main menu.
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class CommandAttribute : Attribute
    {
        public readonly string Name, Help;
        public readonly bool Act;
        public bool Menu;
        public bool Test; // Test: works only while the player has the testing tools on
        public bool Always; // Always: allowed in read-only mode (time and camera only)
        public CommandAttribute(string name, string help, string access = "Act")
        {
            Name = name;
            Help = help;
            Act = access != "Read";
        }
    }
}
