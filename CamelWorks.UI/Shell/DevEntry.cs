using System;
using CamelWorks.UI.Views;

namespace CamelWorks.UI.Shell
{
    /// <summary>
    /// What a ribbon press does, apart from the ribbon.
    ///
    /// The plug-in class is what Navisworks loads once and keeps; this is the routing it runs. It is
    /// separate so that a developer build loaded later, under another assembly name, can be asked
    /// to run a press by reflection with nothing of the first build in the way. See
    /// <see cref="DevReload"/>.
    /// </summary>
    public static class DevEntry
    {
        /// <summary>Run one ribbon command.</summary>
        /// <param name="commandId">The command id, as CamelWorks.xaml names it.</param>
        /// <returns>Something to tell the user, or null when the command opened what it should.</returns>
        public static string? Execute(string commandId)
        {
            Host.Ensure();

            var command = CommandCatalogue.Find(commandId);

            // A button in the XAML with no entry in the catalogue. Named rather than ignored:
            // silently doing nothing is the one behaviour a user cannot report usefully.
            if (command == null)
                return "CamelWorks has no handler for the command \"" + commandId + "\".\n\n"
                       + "This means the ribbon layout and the command catalogue have got out of step, "
                       + "which is a bug in this build rather than anything you did.";

            try
            {
                if (command.AppId != null) return AppWindow.Show(command.AppId);

                // A catalogue entry naming neither. There are none, and a button that does
                // nothing is the one failure a user cannot report, so it says so.
                if (command.ToolId == null)
                    return command.Title + " does not name anything to open. This is a bug in "
                           + "this build rather than anything you did.";

                if (command.Tool?.Shape == ToolShape.Act) return Actions.Run(command.Id);

                return ToolViews.Open(command.ToolId);
            }
            catch (Exception e)
            {
                // A plug-in command that throws takes the host's message loop with it in some
                // versions. Whatever went wrong, it stops here and is shown as text.
                return command.Title + " could not run.\n\n" + e.Message;
            }
        }
    }
}
