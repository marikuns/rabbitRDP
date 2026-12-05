// Base namespace for the native plumbing (Native.cs/Log.cs/CertificatePrompt.cs).
global using Rdp.Shared;
// WinForms/WPF namespaces are intentionally NOT global (they collide on
// Color/Size/Point/Application); each file imports what it needs.
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
