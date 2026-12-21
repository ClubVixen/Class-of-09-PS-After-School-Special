using System;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// "Browse..." for the character creator. In the editor it uses EditorUtility.OpenFilePanel;
/// in a Windows build the standard Windows open-file dialog (comdlg32). Elsewhere it returns
/// null and the creator falls back to typing a path or dropping files in the folder.
/// </summary>
public static class NativeFileDialog
{
	public static bool IsSupported
	{
		get
		{
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
			return true;
#else
			return false;
#endif
		}
	}

	/// <param name="extensions">Without dots, e.g. { "png", "jpg" }.</param>
	public static string OpenFile(string title, string startFolder, string[] extensions, string filterName)
	{
#if UNITY_EDITOR
		return NullIfEmpty(UnityEditor.EditorUtility.OpenFilePanelWithFilters(title, startFolder ?? "", new string[2] { filterName, string.Join(",", extensions) }));
#elif UNITY_STANDALONE_WIN
		try
		{
			return OpenWindows(title, startFolder, extensions, filterName);
		}
		catch (Exception e)
		{
			Debug.LogWarning("[CustomCharacters] File dialog failed: " + e.Message);
			return null;
		}
#else
		return null;
#endif
	}

	private static string NullIfEmpty(string s)
	{
		return string.IsNullOrEmpty(s) ? null : s;
	}

#if !UNITY_EDITOR && UNITY_STANDALONE_WIN
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private class OpenFileName
	{
		public int structSize;
		public IntPtr dlgOwner = IntPtr.Zero;
		public IntPtr instance = IntPtr.Zero;
		public string filter;
		public string customFilter;
		public int maxCustFilter;
		public int filterIndex;
		public string file;
		public int maxFile;
		public string fileTitle;
		public int maxFileTitle;
		public string initialDir;
		public string title;
		public int flags;
		public short fileOffset;
		public short fileExtension;
		public string defExt;
		public IntPtr custData = IntPtr.Zero;
		public IntPtr hook = IntPtr.Zero;
		public string templateName;
		public IntPtr reservedPtr = IntPtr.Zero;
		public int reservedInt;
		public int flagsEx;
	}

	[DllImport("comdlg32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
	private static extern bool GetOpenFileName([In, Out] OpenFileName ofn);

	[DllImport("user32.dll")]
	private static extern IntPtr GetActiveWindow();

	private static string OpenWindows(string title, string startFolder, string[] extensions, string filterName)
	{
		string pattern = "*." + string.Join(";*.", extensions);
		OpenFileName ofn = new OpenFileName();
		ofn.structSize = Marshal.SizeOf(ofn);
		ofn.dlgOwner = GetActiveWindow();
		ofn.filter = filterName + " (" + pattern + ")\0" + pattern + "\0All files\0*.*\0\0";
		ofn.file = new string('\0', 2048);
		ofn.maxFile = ofn.file.Length;
		ofn.fileTitle = new string('\0', 256);
		ofn.maxFileTitle = ofn.fileTitle.Length;
		ofn.initialDir = startFolder;
		ofn.title = title;
		// OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR
		ofn.flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008;
		if (GetOpenFileName(ofn))
		{
			return ofn.file.TrimEnd('\0');
		}
		return null;
	}
#endif
}
