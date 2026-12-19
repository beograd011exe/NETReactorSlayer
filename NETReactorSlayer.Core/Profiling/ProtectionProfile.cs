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
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NETReactorSlayer.Core.Profiling
{
    /// <summary>
    ///     Version and protection profile of the analysed target: which .NET Reactor generation and runtime copy
    ///     produced it, which protection features are present, and what the slayer recovered. The stages fill it
    ///     in as they run; <see cref="Describe" /> is logged as a one-line summary and <see cref="ToJson" /> can
    ///     be written with <c>--profile</c>.
    /// </summary>
    public sealed class ProtectionProfile
    {
        // ---- target ------------------------------------------------------------------------------------
        public string TargetPath { get; set; }
        public string TargetFileName { get; set; }
        public long TargetSize { get; set; }
        public string TargetSha256 { get; set; }
        public bool StaticOnly { get; set; }
        public bool NativeStub { get; set; }

        // ---- register VM (7.7.2) -----------------------------------------------------------------------
        public bool RegisterVmDetected { get; set; }
        public string RegisterVmKind { get; set; }          // "semantic" | "copyD" | "copyE"
        public string RegisterVmOperandOrder { get; set; }  // semantic A,B,C,D -> encoded slot letters, e.g. "DCAB"
        public int RegisterVmPrograms { get; set; }
        public int RegisterVmMethodsRestored { get; set; }
        public int RegisterVmMethodsFailed { get; set; }

        // ---- legacy stack VM (6.x) ---------------------------------------------------------------------
        public bool StackVmDetected { get; set; }
        public int StackVmMethodsRestored { get; set; }

        // ---- NecroBit ----------------------------------------------------------------------------------
        public bool NecroBitDetected { get; set; }
        public string NecroBitGeneration { get; set; }      // "7.x body table" | "legacy native"
        public int NecroBitBodiesRestored { get; set; }
        public string DecrypterKind { get; set; }            // V1/V2/V3/V4/V5 resource decrypter variant
        public string DecrypterVersion { get; set; }         // V69 (6.9-era) / V6X (older 6.x)

        /// <summary>Fine-grained version hint from the resource decrypter signature.</summary>
        public string DecrypterVersionHint
        {
            get
            {
                if (DecrypterVersion == "V69")
                    return "6.9";
                if (DecrypterVersion == "V6X")
                    return "6.5";
                return null;
            }
        }

        // ---- protection features -----------------------------------------------------------------------
        public bool AntiTamper { get; set; }
        public bool AntiDebug { get; set; }
        public bool RsaSignatureCheck { get; set; }
        public int NativeInitializers { get; set; }
        public bool ControlFlowObfuscation { get; set; }
        public bool StringEncryption { get; set; }
        public int StringsDecrypted { get; set; }
        public bool ResourceEncryption { get; set; }
        public bool ProxyCalls { get; set; }
        public int ProxyCallsFixed { get; set; }
        public bool TokenObfuscation { get; set; }
        public bool Renaming { get; set; }
        public int MethodsInlined { get; set; }

        /// <summary>Best-effort .NET Reactor generation label derived from the observed runtime copy.</summary>
        public string ReactorVersion
        {
            get
            {
                if (RegisterVmDetected)
                    return "7.7.2";
                if (NecroBitGeneration == "7.x body table")
                    return "7.x";
                if (DecrypterVersionHint != null)
                    return DecrypterVersionHint;
                if (NecroBitGeneration == "legacy native" || StackVmDetected)
                    return "6.x";
                return "unknown";
            }
        }

        public string RegisterVmLabel
        {
            get
            {
                switch (RegisterVmKind)
                {
                    case "semantic":
                        return "semantic opcodes" +
                               (string.IsNullOrEmpty(RegisterVmOperandOrder) ? "" : " (operand order " + RegisterVmOperandOrder + ")");
                    case "copyD":
                        return "runtime copy D (handler-number map)";
                    case "copyE":
                        return "runtime copy E (handler-number map)";
                    default:
                        return RegisterVmKind;
                }
            }
        }

        public List<string> DetectedFeatures()
        {
            var features = new List<string>();
            if (RegisterVmDetected) features.Add("code-virtualization (register VM)");
            if (StackVmDetected) features.Add("code-virtualization (stack VM)");
            if (NecroBitDetected) features.Add("necrobit");
            if (AntiTamper) features.Add("anti-tamper");
            if (RsaSignatureCheck) features.Add("rsa-signature-check");
            if (AntiDebug) features.Add("anti-debug");
            if (ControlFlowObfuscation) features.Add("control-flow");
            if (StringEncryption) features.Add("string-encryption");
            if (ResourceEncryption) features.Add("resource-encryption");
            if (ProxyCalls) features.Add("hide-calls/proxy");
            if (TokenObfuscation) features.Add("token-obfuscation");
            if (Renaming) features.Add("renaming");
            return features;
        }

        /// <summary>One-line human readable summary for the console log.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append(".NET Reactor ").Append(ReactorVersion);
            if (RegisterVmDetected)
            {
                sb.Append(" | register VM: ").Append(RegisterVmLabel);
                sb.Append(", ").Append(RegisterVmPrograms).Append(" program(s), ")
                    .Append(RegisterVmMethodsRestored).Append(" method(s) restored");
                if (RegisterVmMethodsFailed > 0)
                    sb.Append(", ").Append(RegisterVmMethodsFailed).Append(" failed");
            }
            if (StackVmDetected)
                sb.Append(" | stack VM: ").Append(StackVmMethodsRestored).Append(" method(s) restored");
            if (NecroBitDetected)
                sb.Append(" | NecroBit: ").Append(NecroBitGeneration ?? "unknown")
                    .Append(", ").Append(NecroBitBodiesRestored).Append(" body(ies) restored");
            if (DecrypterVersionHint != null)
                sb.Append(" (decrypter signature ").Append(DecrypterVersion).Append(")");
            var features = DetectedFeatures();
            if (features.Count > 0)
                sb.Append(" | features: ").Append(string.Join(", ", features));
            return sb.ToString();
        }

        public void FillTargetHash(byte[] bytes)
        {
            if (bytes == null)
                return;
            using (var sha = SHA256.Create())
                TargetSha256 = ToHex(sha.ComputeHash(bytes));
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
                sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>Minimal hand-written JSON report (works on every target framework).</summary>
        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            Field(sb, "tool", "NETReactorSlayer++", true);
            Field(sb, "target_path", TargetPath, true);
            Field(sb, "target_file", TargetFileName, true);
            sb.Append("  \"target_size\": ").Append(TargetSize).Append(",\n");
            Field(sb, "target_sha256", TargetSha256, true);
            sb.Append("  \"static_only\": ").Append(StaticOnly ? "true" : "false").Append(",\n");
            sb.Append("  \"native_stub\": ").Append(NativeStub ? "true" : "false").Append(",\n");
            Field(sb, "reactor_version", ReactorVersion, true);
            sb.Append("  \"register_vm\": {\n");
            sb.Append("    \"detected\": ").Append(RegisterVmDetected ? "true" : "false").Append(",\n");
            Field(sb, "kind", RegisterVmKind, true, 4);
            Field(sb, "label", RegisterVmDetected ? RegisterVmLabel : null, true, 4);
            Field(sb, "operand_order", RegisterVmOperandOrder, true, 4);
            sb.Append("    \"programs\": ").Append(RegisterVmPrograms).Append(",\n");
            sb.Append("    \"methods_restored\": ").Append(RegisterVmMethodsRestored).Append(",\n");
            sb.Append("    \"methods_failed\": ").Append(RegisterVmMethodsFailed).Append("\n");
            sb.Append("  },\n");
            sb.Append("  \"stack_vm\": {\n");
            sb.Append("    \"detected\": ").Append(StackVmDetected ? "true" : "false").Append(",\n");
            sb.Append("    \"methods_restored\": ").Append(StackVmMethodsRestored).Append("\n");
            sb.Append("  },\n");
            sb.Append("  \"necrobit\": {\n");
            sb.Append("    \"detected\": ").Append(NecroBitDetected ? "true" : "false").Append(",\n");
            Field(sb, "generation", NecroBitGeneration, true, 4);
            Field(sb, "decrypter_kind", DecrypterKind, true, 4);
            Field(sb, "decrypter_version", DecrypterVersion, true, 4);
            Field(sb, "decrypter_version_hint", DecrypterVersionHint, true, 4);
            sb.Append("    \"bodies_restored\": ").Append(NecroBitBodiesRestored).Append("\n");
            sb.Append("  },\n");
            sb.Append("  \"features\": {\n");
            Feature(sb, "anti_tamper", AntiTamper);
            Feature(sb, "anti_debug", AntiDebug);
            Feature(sb, "rsa_signature_check", RsaSignatureCheck);
            sb.Append("    \"native_initializers\": ").Append(NativeInitializers).Append(",\n");
            Feature(sb, "control_flow", ControlFlowObfuscation);
            Feature(sb, "string_encryption", StringEncryption);
            sb.Append("    \"strings_decrypted\": ").Append(StringsDecrypted).Append(",\n");
            Feature(sb, "resource_encryption", ResourceEncryption);
            Feature(sb, "proxy_calls", ProxyCalls);
            sb.Append("    \"proxy_calls_fixed\": ").Append(ProxyCallsFixed).Append(",\n");
            Feature(sb, "token_obfuscation", TokenObfuscation);
            Feature(sb, "renaming", Renaming);
            sb.Append("    \"methods_inlined\": ").Append(MethodsInlined).Append("\n");
            sb.Append("  }\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        private static void Field(StringBuilder sb, string name, string value, bool comma, int indent = 2)
        {
            sb.Append(' ', indent).Append('"').Append(name).Append("\": ");
            if (value == null)
                sb.Append("null");
            else
                sb.Append('"').Append(Escape(value)).Append('"');
            sb.Append(comma ? ",\n" : "\n");
        }

        private static void Feature(StringBuilder sb, string name, bool value)
        {
            sb.Append("    \"").Append(name).Append("\": ").Append(value ? "true" : "false").Append(",\n");
        }

        private static string Escape(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (var c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c > 0x7E)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }

            return sb.ToString();
        }
    }
}
