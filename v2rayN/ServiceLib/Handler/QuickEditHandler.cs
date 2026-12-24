namespace ServiceLib.Handler;

/// <summary>
/// Local patch: quick edit for the selected profiles from the context menu.
/// Remarks and address support overwrite and replace; global only supports
/// replace and searches the non-credential text fields (remarks, address,
/// SNI, verify name, transport host/path and gRPC authority/service name).
/// Credentials and keys (password/UUID, username, public key, short id,
/// certificates, ECH) are never touched.
/// </summary>
public enum EQuickEditTarget
{
    Remarks,
    Address,
    Global,
}

public enum EQuickEditMode
{
    Overwrite,
    Replace,
}

public static class QuickEditHandler
{
    /// <summary>
    /// Applies the edit in place. Returns the number of profiles changed.
    /// Overwrite requires a non-empty new value; replace requires a
    /// non-empty old value and allows an empty new value (deletion).
    /// </summary>
    public static int Apply(
        IEnumerable<ProfileItem> items,
        EQuickEditTarget target,
        EQuickEditMode mode,
        string? oldText,
        string? newText)
    {
        if (mode == EQuickEditMode.Overwrite)
        {
            if (newText.IsNullOrEmpty() || target == EQuickEditTarget.Global)
            {
                return 0;
            }
        }
        else if (oldText.IsNullOrEmpty())
        {
            return 0;
        }

        var changed = 0;
        foreach (var item in items)
        {
            var before = Snapshot(item);
            switch (target)
            {
                case EQuickEditTarget.Remarks:
                    item.Remarks = mode == EQuickEditMode.Overwrite
                        ? newText!.Trim()
                        : Replace(item.Remarks, oldText!, newText);
                    break;
                case EQuickEditTarget.Address:
                    if (!item.IsComplex())
                    {
                        item.Address = mode == EQuickEditMode.Overwrite
                            ? newText!.Trim()
                            : Replace(item.Address, oldText!, newText);
                    }
                    break;
                case EQuickEditTarget.Global:
                    ApplyGlobalReplace(item, oldText!, newText);
                    break;
            }

            if (Snapshot(item) != before)
            {
                changed++;
            }
        }

        return changed;
    }

    private static void ApplyGlobalReplace(ProfileItem item, string oldText, string? newText)
    {
        item.Remarks = Replace(item.Remarks, oldText, newText);
        if (!item.IsComplex())
        {
            item.Address = Replace(item.Address, oldText, newText);
        }

        if (item.Sni.IsNotEmpty())
        {
            item.Sni = Replace(item.Sni, oldText, newText);
        }

        if (item.VerifyPeerCertByName.IsNotEmpty())
        {
            item.VerifyPeerCertByName = Replace(item.VerifyPeerCertByName, oldText, newText);
        }

        var transport = item.GetTransportExtra();
        var updated = transport with
        {
            Host = ReplaceNullable(transport.Host, oldText, newText),
            Path = ReplaceNullable(transport.Path, oldText, newText),
            GrpcAuthority = ReplaceNullable(transport.GrpcAuthority, oldText, newText),
            GrpcServiceName = ReplaceNullable(transport.GrpcServiceName, oldText, newText),
        };
        if (updated != transport)
        {
            item.SetTransportExtra(updated);
        }
    }

    private static string Replace(string? value, string oldText, string? newText)
    {
        if (value.IsNullOrEmpty() || !value.Contains(oldText, StringComparison.Ordinal))
        {
            return value ?? string.Empty;
        }

        return value.Replace(oldText, newText ?? string.Empty, StringComparison.Ordinal);
    }

    private static string? ReplaceNullable(string? value, string oldText, string? newText)
    {
        return value.IsNullOrEmpty() ? value : Replace(value, oldText, newText);
    }

    private static string Snapshot(ProfileItem item)
    {
        var transport = item.GetTransportExtra();
        return string.Join(
            "\u001f",
            item.Remarks,
            item.Address,
            item.Sni,
            item.VerifyPeerCertByName,
            transport.Host,
            transport.Path,
            transport.GrpcAuthority,
            transport.GrpcServiceName);
    }
}
