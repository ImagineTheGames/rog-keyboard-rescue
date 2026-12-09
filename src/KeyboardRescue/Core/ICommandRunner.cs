namespace KeyboardRescue.Core
{
    internal interface ICommandRunner
    {
        int Run(string exe, string args, out string output);
    }
}
