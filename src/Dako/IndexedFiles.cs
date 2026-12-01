using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Dako;

internal static class IndexedFiles
{
    internal static string[] Find(string query, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        if (query.Length is < 2 or > 128 || query.Any(char.IsControl))
            return [];
        object? connection = null;
        object? rows = null;
        object? fields = null;
        object? pathField = null;
        try
        {
            if (Type.GetTypeFromProgID("ADODB.Connection") is not { } type)
                return [];
            connection = Activator.CreateInstance(type);
            if (connection is null)
                return [];
            dynamic ado = connection;
            ado.ConnectionTimeout = 3;
            ado.CommandTimeout = 3;
            ado.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';");
            cancellation.ThrowIfCancellationRequested();
            rows = ado.Execute(Query(query));
            cancellation.ThrowIfCancellationRequested();
            dynamic records = rows!;
            fields = records.Fields;
            pathField = ((dynamic)fields!).Item(0);
            var result = new List<string>();
            while (!records.EOF)
            {
                cancellation.ThrowIfCancellationRequested();
                if (((dynamic)pathField!).Value is string path && Path.IsPathFullyQualified(path))
                    result.Add(path);
                records.MoveNext();
            }
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (COMException) { return []; }
        finally
        {
            Release(pathField);
            Release(fields);
            Release(rows);
            Release(connection);
        }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.ReleaseComObject(value);
    }

    internal static string Query(string input)
    {
        var literal = string.Concat(input.Select(character => character switch
        {
            '\'' => "''",
            '%' => "[%]",
            '_' => "[_]",
            '[' => "[[]",
            _ => character.ToString()
        }));
        return $"SELECT TOP 40 System.ItemPathDisplay FROM SYSTEMINDEX WHERE SCOPE='file:' " +
            $"AND System.ItemPathDisplay LIKE '%{literal}%' ORDER BY System.DateModified DESC";
    }
}
