# Shadow Answers

Shadow Answers marks recommended replies with an asterisk during English Shadow negotiations in Persona 5 Royal (PC). GameBanana release 1.0.0 used internal DLL version 1.2.0. This source release sets the build version to 1.0.0 to match the public release.

[GameBanana release](https://gamebanana.com/mods/765372)

## Build

Install a .NET SDK with .NET 9 targeting support. Install Reloaded-II, CRI FileSystem V2 Hook and the BMD Emulator for File Emulation Framework. The project references their assemblies in the Reloaded-II installation.

From the repository root, run the following command with your Reloaded-II path.

    dotnet build shadow-answers/ShadowAnswers.csproj -c Release -p:ReloadedDir="C:\Reloaded-II"

The build writes Thieves.ShadowAnswers.dll to shadow-answers/bin/Release/net9.0/. The project embeds ShadowHints.json and compiles the shared files in answers-shared.
