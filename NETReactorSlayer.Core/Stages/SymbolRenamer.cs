/*
    Copyright (C) 2021 CodeStrikers.org
    This file is part of NETReactorSlayer.
    NETReactorSlayer is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.
    NETReactorSlayer is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.
    You should have received a copy of the GNU General Public License
    along with NETReactorSlayer.  If not, see <http://www.gnu.org/licenses/>.
*/

using System;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Resources;
using NETReactorSlayer.Core.Abstractions;
using NETReactorSlayer.De4dot;
using NETReactorSlayer.De4dot.Renamer;

namespace NETReactorSlayer.Core.Stages
{
    internal class SymbolRenamer : IStage
    {
        public void Run(IContext context)
        {
            // XAML/BAML binds members and x:Class types by name; the renamer does not rewrite BAML.
            if (!context.Options.ForceRename && HasBaml(context))
            {
                context.Logger.Warn("WPF/BAML resources found: renaming skipped so XAML bindings keep working. " +
                                    "Use --force-rename to rename anyway.");
                return;
            }

            context.Info.Profile.Renaming = true;
            context.Logger.Info("Renaming obfuscated symbols...");
            var deobfuscator =
                new DeobfuscatorInfo(context.Module, context.Options.RenameShort).CreateDeobfuscator();
            var obfuscatedFile = new ObfuscatedFile(context.Module, deobfuscator);
            obfuscatedFile.DeobfuscatorOptions.RenamerFlags = context.Options.RenamerFlags;
            new Renamer(obfuscatedFile).Rename();
        }

        // A WinForms app can carry an empty or non-WPF "*.g.resources" (seen as a decoy), so look inside it.
        private static bool HasBaml(IContext context)
        {
            foreach (var resource in context.Module.Resources.OfType<EmbeddedResource>()
                         .Where(x => x.Name.String.EndsWith(".g.resources")))
                try
                {
                    if (ResourceReader.Read(context.Module, resource.CreateReader()).ResourceElements
                        .Any(x => x.Name.EndsWith(".baml", StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
                catch
                {
                    return true; // unreadable: assume WPF rather than risk breaking XAML bindings
                }

            return false;
        }
    }
}