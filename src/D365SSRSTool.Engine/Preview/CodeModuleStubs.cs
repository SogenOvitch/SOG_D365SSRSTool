using System;
using System.Collections.Generic;
using System.Text;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>
    /// Visual Basic stand-ins, for the report's embedded code, of the methods the server RDL calls in its code modules
    /// (<c>Microsoft.Dynamics.Framework.Reports</c> and the model's business-logic assemblies). The real ones open an
    /// AOS session (<c>ClientServicesProxy</c>, <c>FullTrustMethodHelper.BeginSessionRequest</c>), so a preview
    /// without D365 cannot call them. Each stand-in keeps the real method's contract where it can: values pass through,
    /// dates and amounts are formatted, links become nothing.
    /// </summary>
    internal static class CodeModuleStubs
    {
        /// <summary>The company the preview runs in (also the <c>AX_CompanyName</c> parameter).</summary>
        public const string Company = "DAT";

        private const string Helpers =
@"Private Function Stub_Arg(ByVal args() As Object, ByVal index As Integer) As Object
    If args Is Nothing OrElse index >= args.Length OrElse TypeOf args(index) Is DBNull Then Return Nothing
    Return args(index)
End Function

Private Function Stub_Str(ByVal value As Object) As String
    If value Is Nothing Then Return """"
    Return CStr(value)
End Function

Private Function Stub_Culture(ByVal name As Object) As System.Globalization.CultureInfo
    Try
        Return New System.Globalization.CultureInfo(Stub_Str(name))
    Catch
        Return System.Globalization.CultureInfo.InvariantCulture
    End Try
End Function

Private Function Stub_Date(ByVal value As Object, ByVal format As Object, ByVal culture As Object) As Object
    If value Is Nothing Then Return """"
    Try
        Return CDate(value).ToString(If(Stub_Str(format) = """", ""d"", Stub_Str(format)), Stub_Culture(culture))
    Catch
        Return CDate(value).ToString(Stub_Culture(culture))
    End Try
End Function
";

        /// <summary>
        /// The body of the stand-in for a method, by name; false when the
        /// method is not one of the known ones (its stand-in then returns Nothing).
        /// </summary>
        public static bool TryGetBody(string methodName, out string body)
        {
            body = Body(methodName);
            if (body != null) return true;
            body = "Return Nothing";
            return false;
        }

        /// <summary>The embedded code holding one stand-in per method (<c>Code.&lt;Class&gt;_&lt;Method&gt;</c>).</summary>
        /// <param name="edtFormats">
        /// What <c>GetExtendedDataTypeFormat</c> returns per EDT name (any case) for the rendering culture: the names the
        /// expressions pass, worked out from the metadata (the real method asks the AOS).
        /// </param>
        public static string BuildCode(IEnumerable<KeyValuePair<string, string>> classAndMethods, IReadOnlyDictionary<string, string> edtFormats)
        {
            var code = new StringBuilder();
            code.AppendLine("' Stand-ins for the Dynamics 365 code modules, which need an AOS session (D365SSRSTool preview copy).");
            code.Append(Helpers);
            foreach (KeyValuePair<string, string> pair in classAndMethods)
            {
                string body;
                if (pair.Value == "GetExtendedDataTypeFormat") body = EdtFormatBody(edtFormats);
                else TryGetBody(pair.Value, out body);
                code.AppendLine();
                code.AppendLine($"Public Function {FunctionName(pair.Key, pair.Value)}(ByVal ParamArray args() As Object) As Object");
                foreach (string line in body.Split('\n')) code.AppendLine("    " + line.TrimEnd('\r'));
                code.AppendLine("End Function");
            }
            return code.ToString();
        }

        public static string FunctionName(string className, string methodName) => className + "_" + methodName;

        /// <summary>(edtName, culture): the format per name, Nothing (the value's default format) for an EDT without one.</summary>
        private static string EdtFormatBody(IReadOnlyDictionary<string, string> formats)
        {
            if (formats == null || formats.Count == 0) return "Return Nothing";
            var body = new StringBuilder("Select Case LCase(Stub_Str(Stub_Arg(args, 0)))\n");
            foreach (KeyValuePair<string, string> pair in formats)
                if (!string.IsNullOrEmpty(pair.Value)) body.Append($"    Case {VbString(pair.Key.ToLowerInvariant())} : Return {VbString(pair.Value)}\n");
            body.Append("End Select\nReturn Nothing");
            return body.ToString();
        }

        private static string VbString(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";

        // Contracts from Microsoft.Dynamics.Framework.Reports 7.0.7606.56 (BuiltInMethods, DataMethodUtility).
        private static string Body(string method)
        {
            switch (method)
            {
                // Open the session and give the company back.
                case "UpdateAxContextPartition":
                case "UpdateAxContext":
                case "UpdateCompanyNameParameter":
                    return "Return Stub_Arg(args, 0)";
                // Close the session and give the data method's value back.
                case "PostDataMethodEvaluation":
                    return "Return Stub_Arg(args, 1)";

                case "CurrentUserCompany":
                case "GetUserCompany":
                case "GetDefaultCompanyName":
                    return $"Return \"{Company}\"";
                case "GetFullCompanyName":
                case "GetFullCompanyNameForUser":
                    return "Return \"Preview company (\" & Stub_Str(Stub_Arg(args, 0)) & \")\"";

                case "ConvertUtcToAxUserTimeZone":
                    return "Return Stub_Arg(args, 1)";
                case "ConvertUtcToAxUserTimeZoneForUser":         // (company, user, dateTime, format, culture)
                    return "Return Stub_Date(Stub_Arg(args, 2), Stub_Arg(args, 3), Stub_Arg(args, 4))";
                case "ToDisplayStringDate":                       // (culture, date, format)
                    return "Return Stub_Date(Stub_Arg(args, 1), Stub_Arg(args, 2), Stub_Arg(args, 0))";
                case "ToDisplayStringAmount":                     // (culture, amount, displayZero)
                    return "Dim amount As Double = CDbl(If(Stub_Arg(args, 1), 0))\n" +
                           "If amount = 0 AndAlso Not CBool(If(Stub_Arg(args, 2), False)) Then Return \"\"\n" +
                           "Return amount.ToString(\"N2\", Stub_Culture(Stub_Arg(args, 0)))";
                case "ConvertAXTimeToDateTime":                   // seconds since midnight
                    return "Return Date.Today.AddSeconds(CDbl(If(Stub_Arg(args, 0), 0)))";
                case "AosUtcNow":
                    return "Return Date.UtcNow";

                // The real one reads the EDT's format from the AOS: BuildCode gives the formats it knows, Nothing keeps
                // the value's default format.
                case "GetExtendedDataTypeFormat":
                case "GetUserPreferredCalendar":
                    return "Return Nothing";
                case "GetAXLanguageCultureInfo":
                case "MapAXLanguageToCultureSupportedBySSRS":
                    return "Return Stub_Culture(Stub_Arg(args, 0))";
                case "IsArabicLanguage":
                    return "Return Stub_Str(Stub_Arg(args, 0)).StartsWith(\"ar\", StringComparison.OrdinalIgnoreCase)";
                case "GetEnumLabelFromValue":                     // (enumName, valueId, language, user)
                    return "Return Stub_Str(Stub_Arg(args, 0)) & \".\" & Stub_Str(Stub_Arg(args, 1))";
                case "GetDateTimeParameterLabel":
                case "GetDoubleParameterLabel":
                    return "Return Stub_Str(Stub_Arg(args, 0)) & \": \" & Stub_Str(Stub_Arg(args, 1))";
                case "ConvertAXContainerToImageBytes":
                    return "Return Stub_Arg(args, 0)";

                // Links into the D365 client: inert in a preview.
                case "GenerateLinkToAXMenuItem":
                case "GenerateDrillThroughLink":
                case "ReportInitialize":
                    return "Return Nothing";
            }

            if (method.IndexOf("Drill", StringComparison.Ordinal) >= 0 || method.EndsWith("Url", StringComparison.Ordinal))
                return "Return Nothing";
            return null;
        }
    }
}
