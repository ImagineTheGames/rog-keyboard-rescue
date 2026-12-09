using System.Xml.Linq;

namespace KeyboardRescue.Setup
{
    /// <summary>Task Scheduler definition for a SYSTEM task that runs KeyboardRescue.exe with fixed arguments.</summary>
    internal static class TaskXml
    {
        private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        public static string Build(string exePath, string args, bool bootTrigger)
        {
            var triggers = new XElement(Ns + "Triggers");
            if (bootTrigger)
                triggers.Add(new XElement(Ns + "BootTrigger", new XElement(Ns + "Enabled", "true")));

            var doc = new XElement(Ns + "Task",
                new XAttribute("version", "1.4"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Author", "Keyboard Rescue"),
                    new XElement(Ns + "Description",
                        "Keyboard Rescue: runs \"KeyboardRescue.exe " + args + "\" to recover a frozen ASUS N-KEY keyboard.")),
                triggers,
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "UserId", "S-1-5-18"),
                        new XElement(Ns + "RunLevel", "HighestAvailable"))),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "AllowHardTerminate", "true"),
                    new XElement(Ns + "StartWhenAvailable", "false"),
                    new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                    new XElement(Ns + "IdleSettings",
                        new XElement(Ns + "StopOnIdleEnd", "false"),
                        new XElement(Ns + "RestartOnIdle", "false")),
                    new XElement(Ns + "AllowStartOnDemand", "true"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Hidden", "false"),
                    new XElement(Ns + "RunOnlyIfIdle", "false"),
                    new XElement(Ns + "WakeToRun", "false"),
                    new XElement(Ns + "ExecutionTimeLimit", "PT2M"),
                    new XElement(Ns + "Priority", "4")),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", "\"" + exePath + "\""),
                        new XElement(Ns + "Arguments", args))));

            return doc.ToString();
        }
    }
}
