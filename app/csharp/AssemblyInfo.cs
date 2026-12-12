using System.Reflection;
using System.Runtime.InteropServices;

#if CLAUDE
[assembly: AssemblyTitle("agentsii Claude Setup")]
[assembly: AssemblyDescription("Adds Claude (agentsii), a second Claude app on agentsii models, and sets up Claude Code. Paste your API key, choose a model, and it sets everything up.")]
[assembly: AssemblyProduct("agentsii Claude Setup")]
#else
[assembly: AssemblyTitle("agentsii Codex Setup")]
[assembly: AssemblyDescription("Connects the Codex app to agentsii. Paste your API key, choose a model, and it sets everything up.")]
[assembly: AssemblyProduct("agentsii Codex Setup")]
#endif
[assembly: AssemblyCompany("agentsii")]
[assembly: AssemblyCopyright("(c) 2026 agentsii. All rights reserved.")]
[assembly: AssemblyTrademark("agentsii")]
[assembly: AssemblyVersion("2.2.0.0")]
[assembly: AssemblyFileVersion("2.2.0.0")]
[assembly: ComVisible(false)]
