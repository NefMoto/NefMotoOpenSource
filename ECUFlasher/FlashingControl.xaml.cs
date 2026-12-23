/*
Nefarious Motorsports ME7 ECU Flasher
Copyright (C) 2017  Nefarious Motorsports Inc

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <http://www.gnu.org/licenses/>.

Contact by Email: tony@nefariousmotorsports.com
*/

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Xml.Serialization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Security.Cryptography;
using Path = System.IO.Path;

using Communication;
using Shared;
using ApplicationShared;

namespace ECUFlasher
{
    public partial class FlashingControl : BaseUserControl
    {
        public FlashingControl()
        {
            FlashMemoryImage = new MemoryImage();
            FlashMemoryLayout = null;

            IsFlashFileOK = false;
            IsMemoryLayoutOK = false;

            FileNameToFlash = "";
            MemoryLayoutFileName = "";

            AvailableMemoryLayouts = new ObservableCollection<string>();
            SelectedMemoryLayout = null;

            InitializeComponent();

#if DEBUG
            AddDebugFlashButtons();
#endif

            PopulateMemoryLayouts();
            if (App?.Preferences != null)
            {
                string layoutFile = App.Preferences.MemoryLayoutFile;
                if (!String.IsNullOrEmpty(layoutFile) && !File.Exists(layoutFile))
                {
                    string renamed = layoutFile.Replace("ME7 29F", "29F");
                    if (File.Exists(renamed))
                    {
                        layoutFile = renamed;
                    }
                }
                MemoryLayoutFileName = layoutFile;
                FileNameToFlash = App.Preferences.FlashFile;
            }

            // Watch for protocol changes to update IsMemoryLayoutEnabled
            if (App != null)
            {
                App.PropertyChanged += App_PropertyChanged;
                _watchedCommInterface = App.CommInterface;
                if (_watchedCommInterface != null)
                {
                    _watchedCommInterface.PropertyChanged += CommInterface_PropertyChanged;
                }
            }
        }

        private CommunicationInterface _watchedCommInterface;

        private void App_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "CommInterface")
            {
                if (_watchedCommInterface != null)
                {
                    _watchedCommInterface.PropertyChanged -= CommInterface_PropertyChanged;
                }

                _watchedCommInterface = App.CommInterface;
                if (_watchedCommInterface != null)
                {
                    _watchedCommInterface.PropertyChanged += CommInterface_PropertyChanged;
                }

                OnPropertyChanged(new PropertyChangedEventArgs("IsMemoryLayoutEnabled"));
                OnPropertyChanged(new PropertyChangedEventArgs("MemoryLayoutToolTip"));
                OnPropertyChanged(new PropertyChangedEventArgs("IsVerifyWriteEnabled"));
                OnPropertyChanged(new PropertyChangedEventArgs("IsVerifyReadEnabled"));
                OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));

                // Switching protocol replaces CommInterface. CurrentProtocol does not change on the old object.
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode &&
                    App.CommInterface.IsConnected() && IsFlashFileOK)
                {
                    TryAutoDetectLayoutForBootmode();
                }
                else
                {
                    ApplyDetectedLayoutIfAny();
                }
            }
        }

        private void CommInterface_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "CurrentProtocol")
            {
                OnPropertyChanged(new PropertyChangedEventArgs("IsMemoryLayoutEnabled"));
                OnPropertyChanged(new PropertyChangedEventArgs("MemoryLayoutToolTip"));
                OnPropertyChanged(new PropertyChangedEventArgs("IsVerifyWriteEnabled"));
                OnPropertyChanged(new PropertyChangedEventArgs("IsVerifyReadEnabled"));
                OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));

                // Re-validate memory layout when protocol changes (to clear errors for bootmode)
                LoadMemoryLayoutFile();
                if (App.CommInterface == null || App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.BootMode)
                {
                    ApplyDetectedLayoutIfAny();
                }

                // For bootmode, try to auto-detect layout if file is already selected
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode &&
                    App.CommInterface.IsConnected() && IsFlashFileOK)
                {
                    TryAutoDetectLayoutForBootmode();
                }
            }
            else if (e.PropertyName == "ConnectionStatus")
            {
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
                {
                    var status = App.CommInterface.ConnectionStatus;
                    if (status == CommunicationInterface.ConnectionStatusType.Disconnected || status == CommunicationInterface.ConnectionStatusType.CommunicationTerminated)
                    {
                        // Drop the in-memory layout so the next bootmode connect detects again.
                        // Keep the detected file name; disconnect-then-KWP reloads it.
                        // Must run on UI thread - PropertyChanged can fire from SendReceive thread
                        bool prompted = mFlashTypeUndetectedPromptShown;
                        mFlashTypeUndetectedPromptShown = false;
                        mFlashDetectPromptGeneration++;
                        if (FlashMemoryLayout != null || IsMemoryLayoutOK || prompted)
                        {
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (App.CommInterface == null || App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.BootMode)
                                {
                                    return;
                                }

                                FlashMemoryLayout = null;
                                IsMemoryLayoutOK = false;
                                string placeholder = "Auto-detected (pending)";
                                if (!AvailableMemoryLayouts.Contains(placeholder))
                                {
                                    AvailableMemoryLayouts.Insert(0, placeholder);
                                }
                                mSelectedMemoryLayout = placeholder;
                                OnPropertyChanged(new PropertyChangedEventArgs("FlashMemoryLayout"));
                                OnPropertyChanged(new PropertyChangedEventArgs("IsMemoryLayoutOK"));
                                OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
                                OnPropertyChanged(new PropertyChangedEventArgs("MemoryLayoutToolTip"));
                            }));
                        }
                    }
                    else if (App.CommInterface.IsConnected())
                    {
                        // Auto-detect layout so read/write are enabled; no flash file required for read
                        TryAutoDetectLayoutForBootmode();
                    }
                }
            }
        }

        private static bool ValidateFileToFlash(MemoryImage flashImage, MemoryLayout flashLayout, out string error)
        {
            error = null;

            if (flashImage != null)
            {
                if (flashImage.EndAddress % 2 != 0)
                {
                    error = "File to flash size must be an even number of bytes";
                }
                else if (flashImage.StartAddress % 2 != 0)
                {
                    error = "File to flash start address must be an even number of bytes";
                }
                else if ((flashLayout != null) && (flashLayout.Validate()) && (flashImage.Size != flashLayout.EndAddress - flashLayout.BaseAddress))
                {
                    error = "File to flash size does not match memory layout size";
                }
            }
            else
            {
                error = "File to flash is unset";
            }

            return (error == null);
        }

        private void LoadFlashFile()
        {
            if (FlashMemoryImage != null)
            {
                FlashMemoryImage.Reset();
            }

            IsFlashFileOK = false;
            string error = null;

            if (FlashMemoryImage == null)
            {
                error = "Internal program error";
            }
            else if (!String.IsNullOrEmpty(FileNameToFlash))
            {
                if (App?.Preferences != null)
                {
                    App.Preferences.FlashFile = FileNameToFlash;
                }

                try
                {
                    var fileBytes = File.ReadAllBytes(FileNameToFlash);
                    FlashMemoryImage = new MemoryImage(fileBytes, 0);

                    ValidateFileToFlash(FlashMemoryImage, FlashMemoryLayout, out error);
                }
                catch (Exception)
                {
                    error = "Could not read flash file";
                }
            }
            else
            {
                error = "No file selected";
            }

            //force and update without setting the property
            OnPropertyChanged(new PropertyChangedEventArgs("FlashMemoryImage"));

            this["FileNameToFlash"] = error;
            IsFlashFileOK = (error == null);

            // For bootmode, try to auto-detect layout when file is selected
            if (IsFlashFileOK && App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode && App.CommInterface.IsConnected())
            {
                TryAutoDetectLayoutForBootmode();
            }
        }

        public string FileNameToFlash
        {
            get { return mFileNameToFlash; }
            set
            {
                mFileNameToFlash = value;

                LoadFlashFile();

                OnPropertyChanged(new PropertyChangedEventArgs("FileNameToFlash"));
            }
        }
        private string mFileNameToFlash;

        private void LoadMemoryLayoutFile()
        {
            // For bootmode, layout is auto-detected - don't require a layout file
            bool isBootMode = App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode;

            // For bootmode, preserve auto-detected layout if it exists
            MemoryLayout preservedAutoDetectedLayout = null;
            bool preservedIsMemoryLayoutOK = false;
            if (isBootMode && FlashMemoryLayout != null && FlashMemoryLayout.Validate() && IsMemoryLayoutOK)
            {
                // Preserve the auto-detected layout
                preservedAutoDetectedLayout = FlashMemoryLayout;
                preservedIsMemoryLayoutOK = IsMemoryLayoutOK;
            }

            if (FlashMemoryLayout != null)
            {
                FlashMemoryLayout.Reset();
                FlashMemoryLayout = null;
            }

            IsMemoryLayoutOK = false;
            string error = null;

            if (!String.IsNullOrEmpty(MemoryLayoutFileName))
            {
                try
                {
                    using (var fStream = new FileStream(MemoryLayoutFileName, FileMode.Open, FileAccess.Read))
                    {
                        var xmlFormat = new XmlSerializer(typeof(MemoryLayout));
                        FlashMemoryLayout = (MemoryLayout)xmlFormat.Deserialize(fStream);
                    }

                    IsMemoryLayoutOK = FlashMemoryLayout.Validate();

                    if (!IsMemoryLayoutOK)
                    {
                        error = FlashMemoryLayout.Error;
                    }
                }
                catch
                {
                    error = "Error reading memory layout file";
                }

                if (App?.Preferences != null)
                {
                    App.Preferences.MemoryLayoutFile = MemoryLayoutFileName;
                }
            }
            else
            {
                // Only show error if not bootmode (bootmode auto-detects layout)
                if (!isBootMode)
                {
                    error = "No file selected";
                }
                else if (preservedAutoDetectedLayout != null)
                {
                    // Restore the auto-detected layout for bootmode
                    FlashMemoryLayout = preservedAutoDetectedLayout;
                    IsMemoryLayoutOK = preservedIsMemoryLayoutOK;
                }
            }

            //force and update without setting the property
            OnPropertyChanged(new PropertyChangedEventArgs("FlashMemoryLayout"));

            this["MemoryLayoutFileName"] = error;
        }

        /// <summary>
        /// Auto-detects flash layout for bootmode via BootstrapInterface.GetBootmodeFlashLayout.
        /// Updates FlashMemoryLayout, IsMemoryLayoutOK. GetBootmodeFlashLayout populates BootstrapInterface layout cache.
        /// No flash file required; runs on connect for read-before-save and write.
        /// </summary>
        private void TryAutoDetectLayoutForBootmode()
        {
            if (App.CommInterface == null || App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.BootMode || !App.CommInterface.IsConnected())
            {
                return;
            }

            if (IsMemoryLayoutOK && FlashMemoryLayout != null && FlashMemoryLayout.Validate()
                && (!String.IsNullOrEmpty(mDetectedLayoutBasename) || FlashMemoryLayout == mDetectedBootmodeLayout))
            {
                return;
            }

            var bootstrapInterface = App.CommInterface as BootstrapInterface;
            if (bootstrapInterface == null)
            {
                return;
            }

            MemoryLayout layout;
            string errorMessage;
            if (!bootstrapInterface.GetBootmodeFlashLayout(out layout, out errorMessage))
            {
                string unavailable = bootstrapInterface.GetBootmodeFlashLayoutUnavailableReason();
                bool showPrompt = !String.IsNullOrEmpty(unavailable) && !mFlashTypeUndetectedPromptShown;
                int promptGeneration = mFlashDetectPromptGeneration;
                if (showPrompt)
                {
                    mFlashTypeUndetectedPromptShown = true;
                    promptGeneration = ++mFlashDetectPromptGeneration;
                }

                // BeginInvoke so the dialog does not block the bootmode send thread.
                Dispatcher.BeginInvoke(new Action(() => ShowBootmodeLayoutDetectionFailed(unavailable, showPrompt, promptGeneration)));
                return;
            }

            ushort deviceID = bootstrapInterface.LastKnownFlashDeviceID;
            MemoryLayout layoutForClosure = layout;
            Dispatcher.Invoke((Action)(() => ApplyBootmodeDetection(deviceID, layoutForClosure)));
        }

        private void ShowBootmodeLayoutDetectionFailed(string unavailableReason, bool showPrompt, int promptGeneration)
        {
            if (App == null || App.CommInterface == null || App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.BootMode)
            {
                return;
            }

            if (showPrompt && (promptGeneration != mFlashDetectPromptGeneration || !App.CommInterface.IsConnected()))
            {
                return;
            }

            string placeholder = String.IsNullOrEmpty(unavailableReason)
                ? "Auto-detected (requires bootmode)"
                : FlashTypeNotDetectedLayoutName;
            if (!AvailableMemoryLayouts.Contains(placeholder))
            {
                AvailableMemoryLayouts.Insert(0, placeholder);
            }
            mSelectedMemoryLayout = placeholder;
            OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
            OnPropertyChanged(new PropertyChangedEventArgs("MemoryLayoutToolTip"));

            if (!showPrompt)
            {
                return;
            }

            App.DisplayStatusMessage("Flash type could not be detected. " + unavailableReason, StatusMessageType.USER);
            App.DisplayUserPrompt(
                "Flash Type Not Detected",
                "The flash type could not be detected. The bootmode runtime was already running, so flash read and write stay disabled."
                + Environment.NewLine + Environment.NewLine
                + unavailableReason,
                UserPromptType.OK);
        }

        private void ApplyBootmodeDetection(ushort deviceID, MemoryLayout generated)
        {
            string basename = BootstrapInterface.GetLayoutBasenameFromDeviceID(deviceID);
            string memoryLayoutsDir = GetMemoryLayoutsDirectory();
            string fullPath = null;
            if (!String.IsNullOrEmpty(basename) && !String.IsNullOrEmpty(memoryLayoutsDir))
            {
                fullPath = Path.Combine(memoryLayoutsDir, basename + MemoryLayout.MEMORY_LAYOUT_FILE_EXT);
                if (!File.Exists(fullPath))
                {
                    fullPath = null;
                }
            }

            if (fullPath != null)
            {
                if (!AvailableMemoryLayouts.Contains(basename))
                {
                    AvailableMemoryLayouts.Add(basename);
                }

                mDetectedLayoutBasename = basename;
                mDetectedBootmodeLayout = null;
                MemoryLayoutFileName = fullPath;
                OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
                OnPropertyChanged(new PropertyChangedEventArgs("MemoryLayoutToolTip"));
                if (IsMemoryLayoutOK && FlashMemoryLayout != null)
                {
                    App.DisplayStatusMessage("Bootmode-detected layout: " + basename, StatusMessageType.USER);
                    return;
                }

                mDetectedLayoutBasename = null;
                mMemoryLayoutFileName = null;
            }

            mDetectedBootmodeLayout = generated;
            ApplyDetectedLayout(generated);
            App.DisplayStatusMessage(
                "Bootmode-detected layout: 0x" + generated.BaseAddress.ToString("X6") + ", " + generated.SectorSizes.Count + " sectors",
                StatusMessageType.USER);
        }

        private void ApplyDetectedLayoutIfAny()
        {
            if (!String.IsNullOrEmpty(mDetectedLayoutBasename))
            {
                if (FlashMemoryLayout == null || !IsMemoryLayoutOK)
                {
                    LoadMemoryLayoutFile();
                }
            }
            else if (mDetectedBootmodeLayout != null && mDetectedBootmodeLayout.Validate())
            {
                ApplyDetectedLayout(mDetectedBootmodeLayout);
                return;
            }

            string basename = MemoryLayoutBasename(mMemoryLayoutFileName);
            if (String.IsNullOrEmpty(basename) || !AvailableMemoryLayouts.Contains(basename) || mSelectedMemoryLayout == basename)
            {
                return;
            }

            mSelectedMemoryLayout = basename;
            OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
        }

        private void ApplyDetectedLayout(MemoryLayout layout)
        {
            FlashMemoryLayout = layout;
            IsMemoryLayoutOK = true;

            string autoDetectedString = $"Auto-detected: {layout.Size / 1024}KB, {layout.SectorSizes.Count} sectors";
            if (!AvailableMemoryLayouts.Contains(autoDetectedString))
            {
                AvailableMemoryLayouts.Insert(0, autoDetectedString);
            }
            mSelectedMemoryLayout = autoDetectedString;

            string tempError;
            IsFlashFileOK = ValidateFileToFlash(FlashMemoryImage, FlashMemoryLayout, out tempError);
            this["FileNameToFlash"] = tempError;

            OnPropertyChanged(new PropertyChangedEventArgs("FlashMemoryLayout"));
            OnPropertyChanged(new PropertyChangedEventArgs("IsMemoryLayoutOK"));
            OnPropertyChanged(new PropertyChangedEventArgs("MemoryLayoutToolTip"));
            OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
            OnPropertyChanged(new PropertyChangedEventArgs("FileNameToFlash"));
        }

        public string MemoryLayoutFileName
        {
            get { return mMemoryLayoutFileName; }
            set
            {
                mMemoryLayoutFileName = value;

                // Update the selected memory layout in the dropdown if the file path matches
                if (!String.IsNullOrEmpty(value))
                {
                    string memoryLayoutsDir = GetMemoryLayoutsDirectory();
                    string basename = MemoryLayoutBasename(value);
                    if (!String.IsNullOrEmpty(memoryLayoutsDir) && !String.IsNullOrEmpty(basename)
                        && AvailableMemoryLayouts.Contains(basename) && mSelectedMemoryLayout != basename)
                    {
                        mSelectedMemoryLayout = basename;
                        OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
                    }
                }
                else
                {
                    // For bootmode, don't clear mSelectedMemoryLayout if it's an auto-detected layout
                    // (it will be updated by TryAutoDetectLayoutForBootmode if needed)
                    bool isBootMode = App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode;
                    if (!isBootMode || (mSelectedMemoryLayout == null || !mSelectedMemoryLayout.StartsWith("Auto-detected")))
                    {
                        if (mSelectedMemoryLayout != null)
                        {
                            mSelectedMemoryLayout = null;
                            OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
                        }
                    }
                }

                LoadMemoryLayoutFile();

                //because changing the memory layout can change if the file to flash is valid
                string tempError;
                IsFlashFileOK = ValidateFileToFlash(FlashMemoryImage, FlashMemoryLayout, out tempError);
                this["FileNameToFlash"] = tempError;

                //force and update without setting the property
                OnPropertyChanged(new PropertyChangedEventArgs("FileNameToFlash"));

                OnPropertyChanged(new PropertyChangedEventArgs("MemoryLayoutFileName"));
            }
        }
        private string mMemoryLayoutFileName;
        private string mDetectedLayoutBasename;
        private MemoryLayout mDetectedBootmodeLayout;
        private bool mFlashTypeUndetectedPromptShown;
        private bool mM38M59Wake;
        private bool mM38M59Slow;
        private int mM38M59Address;
        private byte[] mM38M59Image;
        private uint mM38M59Attempts;
        private int mM38M59ConnectTries;
        private System.Windows.Threading.DispatcherTimer mM38M59ConnectTimer;
        private int mFlashDetectPromptGeneration;
        private const string FlashTypeNotDetectedLayoutName = "Flash type not detected";

        private static string MemoryLayoutBasename(string path)
        {
            string fileName = Path.GetFileName(path);
            if (String.IsNullOrEmpty(fileName))
            {
                return null;
            }

            if (fileName.EndsWith(MemoryLayout.MEMORY_LAYOUT_FILE_EXT))
            {
                return fileName.Substring(0, fileName.Length - MemoryLayout.MEMORY_LAYOUT_FILE_EXT.Length);
            }

            if (fileName.EndsWith(MemoryLayout.MEMORY_LAYOUT_FILE_SHORT_EXT))
            {
                return fileName.Substring(0, fileName.Length - MemoryLayout.MEMORY_LAYOUT_FILE_SHORT_EXT.Length);
            }

            return fileName;
        }

        public ObservableCollection<string> AvailableMemoryLayouts { get; private set; }

        public string SelectedMemoryLayout
        {
            get
            {
                // For bootmode, show auto-detected layout or placeholder
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
                {
                    if (!String.IsNullOrEmpty(mSelectedMemoryLayout)
                        && AvailableMemoryLayouts.Contains(mSelectedMemoryLayout)
                        && !mSelectedMemoryLayout.StartsWith("Auto-detected"))
                    {
                        return mSelectedMemoryLayout;
                    }

                    if (FlashMemoryLayout != null && FlashMemoryLayout.Validate() && IsMemoryLayoutOK)
                    {
                        // Layout is detected, return the auto-detected string
                        if (!String.IsNullOrEmpty(mSelectedMemoryLayout) && mSelectedMemoryLayout.StartsWith("Auto-detected:"))
                        {
                            return mSelectedMemoryLayout;
                        }
                        // Create the string if it doesn't exist
                        string autoDetectedString = $"Auto-detected: {FlashMemoryLayout.Size / 1024}KB, {FlashMemoryLayout.SectorSizes.Count} sectors";
                        if (!AvailableMemoryLayouts.Contains(autoDetectedString))
                        {
                            AvailableMemoryLayouts.Insert(0, autoDetectedString);
                        }
                        return autoDetectedString;
                    }
                    else
                    {
                        // Layout not detected yet, show placeholder
                        string placeholder = "Auto-detected (pending)";
                        if (!AvailableMemoryLayouts.Contains(placeholder))
                        {
                            AvailableMemoryLayouts.Insert(0, placeholder);
                        }
                        return placeholder;
                    }
                }
                return mSelectedMemoryLayout;
            }
            set
            {
                // Ignore changes for bootmode (ComboBox is disabled anyway)
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
                {
                    return;
                }

                if (mSelectedMemoryLayout != value)
                {
                    mSelectedMemoryLayout = value;

                    if (!String.IsNullOrEmpty(value))
                    {
                        // Construct the full path to the memory layout file
                        string memoryLayoutsDir = GetMemoryLayoutsDirectory();
                        if (!String.IsNullOrEmpty(memoryLayoutsDir))
                        {
                            // Find the file with this basename
                            string fullPath = Path.Combine(memoryLayoutsDir, value + MemoryLayout.MEMORY_LAYOUT_FILE_EXT);
                            if (File.Exists(fullPath))
                            {
                                MemoryLayoutFileName = fullPath;
                            }
                            else
                            {
                                // Try without extension in case the basename already includes it
                                fullPath = Path.Combine(memoryLayoutsDir, value);
                                if (File.Exists(fullPath))
                                {
                                    MemoryLayoutFileName = fullPath;
                                }
                            }
                        }
                    }
                    else
                    {
                        MemoryLayoutFileName = "";
                    }

                    OnPropertyChanged(new PropertyChangedEventArgs("SelectedMemoryLayout"));
                }
            }
        }
        private string mSelectedMemoryLayout;

        /// <summary>
        /// Returns true if memory layout selection should be enabled.
        /// Disabled for bootmode (auto-detected from device ID).
        /// </summary>
        public bool IsMemoryLayoutEnabled
        {
            get
            {
                // Disable for bootmode - layout is auto-detected from device ID
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
                {
                    return false;
                }
                return true;
            }
        }

        /// <summary>
        /// Returns tooltip text for memory layout ComboBox.
        /// Shows different message for bootmode with auto-detected layout details or unavailable reason.
        /// </summary>
        public string MemoryLayoutToolTip
        {
            get
            {
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
                {
                    if (FlashMemoryLayout != null && FlashMemoryLayout.Validate())
                    {
                        string tooltip = "Auto-detected layout (BootMode):\n";
                        tooltip += $"Base Address: 0x{FlashMemoryLayout.BaseAddress:X6}\n";
                        tooltip += $"Size: {FlashMemoryLayout.Size} bytes ({FlashMemoryLayout.Size / 1024} KB)\n";
                        tooltip += $"Sectors: {FlashMemoryLayout.SectorSizes.Count}";
                        return tooltip;
                    }
                    // Show specific reason when layout detection failed
                    var bootstrapInterface = App.CommInterface as BootstrapInterface;
                    if (bootstrapInterface != null)
                    {
                        var state = bootstrapInterface.GetBootmodeConnectionState();
                        if (state.FlashLayoutStatus == BootstrapInterface.BootmodeFlashLayoutStatus.Unavailable && !string.IsNullOrEmpty(state.FlashLayoutUnavailableReason))
                        {
                            return "Memory layout unavailable: " + state.FlashLayoutUnavailableReason;
                        }
                    }
                    return "Memory layout will be auto-detected from flash device ID when read/write operation starts";
                }
                if (mDetectedBootmodeLayout != null && FlashMemoryLayout == mDetectedBootmodeLayout)
                {
                    return $"Bootmode-detected layout: {FlashMemoryLayout.Size / 1024}KB, {FlashMemoryLayout.SectorSizes.Count} sectors";
                }
                return MemoryLayoutFileName;
            }
        }

        public bool IsVerifyWriteEnabled
        {
            get { return true; }
        }

        public bool IsVerifyReadEnabled
        {
            get
            {
                if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
                {
                    return true;
                }

                return IsBottomBootFirstBlock();
            }
        }

        private bool IsNotBootmode()
        {
            return App.CommInterface == null || App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.BootMode;
        }

        private string GetMemoryLayoutsDirectory()
        {
            return MemoryLayout.GetLayoutsDirectory();
        }

        private void PopulateMemoryLayouts()
        {
            AvailableMemoryLayouts.Clear();

            string memoryLayoutsDir = GetMemoryLayoutsDirectory();
            if (!String.IsNullOrEmpty(memoryLayoutsDir) && Directory.Exists(memoryLayoutsDir))
            {
                try
                {
                    var files = Directory.GetFiles(memoryLayoutsDir, "*" + MemoryLayout.MEMORY_LAYOUT_FILE_EXT);
                    foreach (var file in files)
                    {
                        string basename = MemoryLayoutBasename(file);
                        if (!String.IsNullOrEmpty(basename) && !AvailableMemoryLayouts.Contains(basename))
                        {
                            AvailableMemoryLayouts.Add(basename);
                        }
                    }
                }
                catch
                {
                    // If we can't read the directory, just leave the list empty
                }
            }

            OnPropertyChanged(new PropertyChangedEventArgs("AvailableMemoryLayouts"));
        }

        public bool IsFlashFileOK
        {
            get { return mIsFlashFileOK; }
            set
            {
                mIsFlashFileOK = value;
                OnPropertyChanged(new PropertyChangedEventArgs("IsFlashFileOK"));
            }
        }
        private bool mIsFlashFileOK;

        public bool IsMemoryLayoutOK
        {
            get { return mIsMemoryLayoutOK; }
            set
            {
                mIsMemoryLayoutOK = value;
                OnPropertyChanged(new PropertyChangedEventArgs("IsMemoryLayoutOK"));
            }
        }
        private bool mIsMemoryLayoutOK;

        public ICommand ChooseFlashFileCommand
        {
            get
            {
                if (_ChooseFlashFileCommand == null)
                {
                    _ChooseFlashFileCommand = new ReactiveCommand(() => TryChooseFlashFile());
                    _ChooseFlashFileCommand.Name = "Choose Flash File";
                    _ChooseFlashFileCommand.Description = "Choose the flash file";
                    _ChooseFlashFileCommand.AddWatchedProperty(App, "OperationInProgress");

                    _ChooseFlashFileCommand.CanExecuteMethod = delegate (List<string> reasonsDisabled)
                    {
                        if (App == null)
                        {
                            reasonsDisabled.Add("Internal program error");
                            return false;
                        }

                        bool result = true;

                        if (App.OperationInProgress)
                        {
                            reasonsDisabled.Add("Operation is in progress");
                            result = false;
                        }

                        return result;
                    };
                }

                return _ChooseFlashFileCommand;
            }
        }
        private ReactiveCommand _ChooseFlashFileCommand;

        private readonly string FLASH_FILE_EXT = ".bin";
        private readonly string FLASH_FILE_FILTER = "Binary Files (*.bin)|*.bin|All Files (*.*)|*.*";

        // True if a file was picked; validation may still fail.
        private bool TryChooseFlashFile()
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = FLASH_FILE_FILTER;
            dialog.CheckFileExists = true;
            dialog.CheckPathExists = true;
            dialog.Title = "Select File to Flash";

            if (App.ShowFileDialog(dialog, FileNameToFlash) != true)
                return false;

            FileNameToFlash = dialog.FileName;
            return true;
        }

        private void OnFlashFilePathOpen(object sender, MouseButtonEventArgs e)
        {
            if (ChooseFlashFileCommand.CanExecute(null))
            {
                ChooseFlashFileCommand.Execute(null);
            }

            e.Handled = true;
        }

        private void OnFlashFilePathContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            e.Handled = true;
        }

        public ReactiveCommand VerifyChecksumsCommand
        {
            get
            {
                if (_VerifyChecksumsCommand == null)
                {
                    _VerifyChecksumsCommand = new ReactiveCommand(this.OnVerifyChecksums);
                    _VerifyChecksumsCommand.Name = "Verify Checksums";
                    _VerifyChecksumsCommand.Description = "Verify the checksums are correct";

                    if (App != null)
                    {
                        _VerifyChecksumsCommand.WatchConnection(App);
                        _VerifyChecksumsCommand.AddWatchedProperty(App, "OperationInProgress");
                        _VerifyChecksumsCommand.AddWatchedProperty(this, "IsFlashFileOK");
                        _VerifyChecksumsCommand.AddWatchedProperty(this, "IsMemoryLayoutOK");
                    }

                    _VerifyChecksumsCommand.CanExecuteMethod = delegate (List<string> reasonsDisabled)
                    {
                        if (App == null)
                        {
                            reasonsDisabled.Add("Internal program error");
                            return false;
                        }

                        if (RejectMe7Only(reasonsDisabled)) return false;

                        bool result = true;

                        if (App.OperationInProgress)
                        {
                            reasonsDisabled.Add("Another operation is in progress");
                            result = false;
                        }

                        if (!IsFlashFileOK)
                        {
                            reasonsDisabled.Add("Specified flash file is not correct");
                            result = false;
                        }

                        if (IsBootmodeChipVerify() && !IsMemoryLayoutOK)
                        {
                            reasonsDisabled.Add("Specified memory layout is not correct");
                            result = false;
                        }

                        return result;
                    };
                }

                return _VerifyChecksumsCommand;
            }
        }
        private ReactiveCommand _VerifyChecksumsCommand;

        private void OnVerifyChecksums()
        {
            if (IsBootmodeChipVerify())
            {
                BeginCheckIfFlashMatches("Confirm Verify Checksums");
                return;
            }

            var validateChecksums = new Checksum.ValidateChecksumsOperation(FlashMemoryImage.RawData);
            validateChecksums.DisplayStatusMessageHandler = App.DisplayStatusMessage;
            App.CurrentOperation = validateChecksums;
            App.CurrentOperation.CompletedOperationEvent += this.OnVerifyChecksumsCompleted;

            App.OperationInProgress = true;
            App.PercentOperationComplete = -1.0f;

            App.DisplayStatusMessage("Verifying checksums are correct.", StatusMessageType.PROGRESS);

            App.CurrentOperation.Start();
        }

        private void OnVerifyChecksumsCompleted(Operation operation, bool success)
        {
            //UI should occur on the UI thread...
            Dispatcher.Invoke((Action)(() =>
            {
                App.PercentOperationComplete = 100.0f;
                App.OperationInProgress = false;

                if (success)
                {
                    var validateOperation = operation as Checksum.ValidateChecksumsOperation;

                    uint numCorrect = validateOperation.NumChecksums - validateOperation.NumIncorrectChecksums;

                    App.DisplayStatusMessage(numCorrect + " of " + validateOperation.NumChecksums + " checksums are correct.", StatusMessageType.USER);

                    if (validateOperation.AreChecksumsCorrect)
                    {
                        App.DisplayStatusMessage("All checksums are correct.", StatusMessageType.USER);
                    }
                    else
                    {
                        App.DisplayStatusMessage("Some checksums are NOT correct.", StatusMessageType.USER);
                    }
                }
                else
                {
                    App.DisplayStatusMessage("Failed to verify checksums are correct.", StatusMessageType.USER);
                }
            }));
        }

        public ReactiveCommand CheckIfFlashMatchesCommand
        {
            get
            {
                if (_CheckIfFlashMatchesCommand == null)
                {
                    _CheckIfFlashMatchesCommand = new ReactiveCommand(this.OnCheckIfFlashMatches);
                    _CheckIfFlashMatchesCommand.Name = "Check if Flash Matches";
                    _CheckIfFlashMatchesCommand.Description = "Check if the loaded file matches the flash memory on the ECU";

                    if (App != null)
                    {
                        _CheckIfFlashMatchesCommand.WatchConnection(App);
                        _CheckIfFlashMatchesCommand.AddWatchedProperty(App, "OperationInProgress");
                        _CheckIfFlashMatchesCommand.AddWatchedProperty(this, "IsMemoryLayoutOK");
                        _CheckIfFlashMatchesCommand.AddWatchedProperty(this, "IsFlashFileOK");
                    }

                    _CheckIfFlashMatchesCommand.CanExecuteMethod = delegate (List<string> reasonsDisabled)
                    {
                        if (App == null)
                        {
                            reasonsDisabled.Add("Internal program error");
                            return false;
                        }

                        if (RejectMe7Only(reasonsDisabled)) return false;

                        bool result = true;

                        if (!IsMemoryLayoutOK)
                        {
                            reasonsDisabled.Add("Specified memory layout is not correct");
                            result = false;
                        }

                        if (!IsFlashFileOK)
                        {
                            reasonsDisabled.Add("Specified flash file is not correct");
                            result = false;
                        }

                        if (!App.CommInterface.IsConnected())
                        {
                            reasonsDisabled.Add("Not connected to ECU");
                            result = false;
                        }

                        if ((App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.KWP2000)
                            && (App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.BootMode))
                        {
                            reasonsDisabled.Add("Not connected with KWP2000 or BootMode protocol");
                            result = false;
                        }

                        if (App.OperationInProgress)
                        {
                            reasonsDisabled.Add("Another operation is in progress");
                            result = false;
                        }

                        return result;
                    };
                }

                return _CheckIfFlashMatchesCommand;
            }
        }
        private ReactiveCommand _CheckIfFlashMatchesCommand;

        private void OnCheckIfFlashMatches()
        {
            BeginCheckIfFlashMatches("Confirm Check if Flash Matches");
        }

        private void BeginCheckIfFlashMatches(string title)
        {
            //done to trigger a reload of the memory layout and flash files and cause them to revalidate
            FileNameToFlash = FileNameToFlash;
            MemoryLayoutFileName = MemoryLayoutFileName;

            if (CheckIfFlashMatchesCommand.IsEnabled)
            {
                if (ConfirmFlashOperation(title, FlashConfirmationKind.CheckIfFlashMatches))
                {
                    CheckIfFlashMatches();
                }
            }
        }

        public ReactiveCommand WriteEntireFlashCommand
        {
            get
            {
                if (_WriteEntireFlashCommand == null)
                {
                    _WriteEntireFlashCommand = new ReactiveCommand(this.OnWriteEntireFlash);
                    _WriteEntireFlashCommand.Name = "Full Write Flash";
                    _WriteEntireFlashCommand.Description = "Write every sector of ECU flash memory with the loaded file";

                    if (App != null)
                    {
                        _WriteEntireFlashCommand.WatchConnection(App);
                        _WriteEntireFlashCommand.AddWatchedProperty(App, "OperationInProgress");
                        _WriteEntireFlashCommand.AddWatchedProperty(this, "IsMemoryLayoutOK");
                        _WriteEntireFlashCommand.AddWatchedProperty(this, "FlashMemoryImage");
                        var kwpRates = App.CommInterfaceViewModel as KWP2000Interface_ViewModel;
                        if (kwpRates != null)
                        {
                            _WriteEntireFlashCommand.AddWatchedProperty(kwpRates, "DesiredBaudRate");
                        }
                    }

                    _WriteEntireFlashCommand.CanExecuteMethod = CanExecuteWriteEntireFlashCommand;
                }

                return _WriteEntireFlashCommand;
            }
        }
        private ReactiveCommand _WriteEntireFlashCommand;

        // Missing/invalid bin must not grey out write: click opens the picker (#143).
        private bool EnsureFlashFileReadyForWrite()
        {
            FileNameToFlash = FileNameToFlash;
            MemoryLayoutFileName = MemoryLayoutFileName;

            if (IsFlashFileOK)
                return true;
            if (!ChooseFlashFileCommand.CanExecute(null) || !TryChooseFlashFile())
                return false;
            if (IsFlashFileOK)
                return true;

            App.DisplayUserPrompt("Flash File Not Valid",
                this["FileNameToFlash"] ?? "Specified flash file is not correct", UserPromptType.OK);
            return false;
        }

        private void StartWriteFlash(ReactiveCommand command, bool diff, string confirmTitle,
            FlashConfirmationKind kind, string logLabel)
        {
            if (!EnsureFlashFileReadyForWrite() || !command.CanExecute(null))
                return;
            if (!ConfirmFlashOperation(confirmTitle, kind))
                return;

            LogLoadedFlashFile(logLabel);
            bool verify = chkVerifyWrite.IsChecked == true;
            OnWriteExternalFlashStarted(FlashMemoryImage.RawData, FlashMemoryLayout, OnWriteFlashCompleted, diff, verify);
        }

        private void OnWriteEntireFlash()
        {
            if (IsHeldKWP1281Session())
            {
                OnWriteCalibration();
                return;
            }

            byte[] image = (FlashMemoryImage != null) ? FlashMemoryImage.RawData : null;
            if (M38M59.Matches(image))
            {
                OnWriteM38M59(image);
                return;
            }

            StartWriteFlash(WriteEntireFlashCommand, false, "Confirm Full Write ECU Flash Memory",
                FlashConfirmationKind.WriteEntire, "Full write");
        }

        private void OnWriteM38M59(byte[] image)
        {
            if (!WriteEntireFlashCommand.CanExecute(null))
            {
                return;
            }

            var kwp = KwpViewModel();
            if ((kwp == null) || (kwp.KWP2000CommInterface == null))
            {
                return;
            }

            bool slow = kwp.DesiredConnectionMethod == KWP2000Interface_ViewModel.ConnectionMethod.SlowInit;
            string line = M38M59Wake.Line(slow, kwp.DesiredBaudRate);
            string body = "Pin 43 is at +12 V.\n"
                + "The open session closes without 0x82.\n"
                + line + "\n"
                + "This erases 0 through 0x" + (image.Length - 1).ToString("X") + " and writes " + image.Length + " bytes.\n"
                + "The engine is not running.";
            if (App.DisplayUserPrompt("Confirm Full Write ECU Flash Memory", body, UserPromptType.OK_CANCEL) != UserPromptResult.OK)
            {
                return;
            }

            KWP2000Interface iface = kwp.KWP2000CommInterface;
            App.DisplayStatusMessage(line, StatusMessageType.PROGRESS);
            iface.ReleaseWithoutStopCommunication();
            // Held true across the wake so the connect ident does not send 10 81 first.
            App.OperationInProgress = true;
            App.PercentOperationComplete = 0.0f;
            mM38M59Image = image;
            mM38M59Attempts = iface.NumConnectionAttempts;
            mM38M59Slow = slow;
            mM38M59Address = 0;
            mM38M59Wake = true;
            BeginM38M59Connect();
        }

        // Connect after the open session's send thread has exited.
        // That exit updates status on this dispatcher, so the timer waits instead of joining.
        private void BeginM38M59Connect()
        {
            StopM38M59ConnectTimer();
            mM38M59ConnectTries = 0;
            mM38M59ConnectTimer = new System.Windows.Threading.DispatcherTimer();
            mM38M59ConnectTimer.Interval = TimeSpan.FromMilliseconds(50);
            mM38M59ConnectTimer.Tick += OnM38M59ConnectTick;
            mM38M59ConnectTimer.Start();
        }

        private void StopM38M59ConnectTimer()
        {
            if (mM38M59ConnectTimer == null)
            {
                return;
            }

            mM38M59ConnectTimer.Stop();
            mM38M59ConnectTimer.Tick -= OnM38M59ConnectTick;
            mM38M59ConnectTimer = null;
        }

        private void OnM38M59ConnectTick(object sender, EventArgs e)
        {
            var kwp = KwpViewModel();
            KWP2000Interface iface = (kwp != null) ? kwp.KWP2000CommInterface : null;
            if (!mM38M59Wake || (iface == null))
            {
                StopM38M59ConnectTimer();
                return;
            }

            if (iface.IsSendReceiveThreadRunning()
                || (iface.ConnectionStatus != CommunicationInterface.ConnectionStatusType.CommunicationTerminated))
            {
                mM38M59ConnectTries++;
                // 40 ticks of 50 ms. Then the init does not start.
                if (mM38M59ConnectTries < 40)
                {
                    return;
                }

                FailM38M59Connect(iface);
                return;
            }

            StopM38M59ConnectTimer();
            iface.ConnectionStatusChangedEvent += OnM38M59Wake;
            byte address = M38M59Wake.Addresses[mM38M59Address];
            if (!M38M59Wake.Start(iface, mM38M59Slow, address))
            {
                FailM38M59Connect(iface);
            }
        }

        private void FailM38M59Connect(KWP2000Interface iface)
        {
            StopM38M59ConnectTimer();
            mM38M59Wake = false;
            iface.ConnectionStatusChangedEvent -= OnM38M59Wake;
            iface.NumConnectionAttempts = mM38M59Attempts;
            iface.FastInitUseConnectAddressOnly = false;
            App.OperationInProgress = false;
            App.DisplayStatusMessage("Init did not start. No speed byte was sent.", StatusMessageType.USER);
        }

        private void OnM38M59Wake(CommunicationInterface comm, CommunicationInterface.ConnectionStatusType status, bool willReconnect)
        {
            if (!mM38M59Wake)
            {
                return;
            }

            if (status == CommunicationInterface.ConnectionStatusType.Connected)
            {
                var connected = comm as KWP2000Interface;
                if ((connected != null) && M38M59Wake.IsKwp1281(connected))
                {
                    FinishM38M59Wake(comm);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        connected.ReleaseWithoutStopCommunication();
                        App.OperationInProgress = false;
                        App.DisplayStatusMessage("Pin 43 is off. No speed byte was sent.", StatusMessageType.USER);
                    }));
                    return;
                }

                FinishM38M59Wake(comm);
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, new Action(() => { App.OperationInProgress = true; }));
                byte[] image = mM38M59Image;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var view = KwpViewModel();
                    if ((view == null) || (view.KWP2000CommInterface == null) || !view.KWP2000CommInterface.IsConnected())
                    {
                        App.OperationInProgress = false;
                        App.DisplayStatusMessage("The wake was not answered. No speed byte was sent.", StatusMessageType.USER);
                        return;
                    }

                    var operation = new FirstWakeFlashOperation(view.KWP2000CommInterface, image, FirstWakeFlashCodec.ProgrammingBaud(view.DesiredBaudRate));
                    StartFlashOperation(operation, OnWriteFlashCompleted, "Writing ECU flash memory.");
                }));
                return;
            }

            if ((status == CommunicationInterface.ConnectionStatusType.CommunicationTerminated) && !willReconnect)
            {
                int next = mM38M59Address + 1;
                if (next < M38M59Wake.Addresses.Length)
                {
                    byte missed = M38M59Wake.Addresses[mM38M59Address];
                    byte coming = M38M59Wake.Addresses[next];
                    mM38M59Address = next;
                    comm.ConnectionStatusChangedEvent -= OnM38M59Wake;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        App.DisplayStatusMessage("0x" + missed.ToString("X2") + " was silent. Trying 0x" + coming.ToString("X2") + ".", StatusMessageType.USER);
                        BeginM38M59Connect();
                    }));
                    return;
                }

                FinishM38M59Wake(comm);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    App.OperationInProgress = false;
                    App.DisplayStatusMessage("Both addresses were silent. No speed byte was sent.", StatusMessageType.USER);
                }));
            }
        }

        private void FinishM38M59Wake(CommunicationInterface comm)
        {
            mM38M59Wake = false;
            comm.ConnectionStatusChangedEvent -= OnM38M59Wake;
            var iface = comm as KWP2000Interface;
            if (iface != null)
            {
                iface.NumConnectionAttempts = mM38M59Attempts;
                iface.FastInitUseConnectAddressOnly = false;
            }
        }

        private void OnWriteCalibration()
        {
            if (!WriteEntireFlashCommand.CanExecute(null))
            {
                return;
            }

            byte[] image = (FlashMemoryImage != null) ? FlashMemoryImage.RawData : null;
            if ((image == null) || (image.Length < KWP1281CalibrationRead.CalibrationSize))
            {
                App.DisplayUserPrompt("Calibration Write", "Load a calibration file or a full flash.", UserPromptType.OK);
                return;
            }

            var kwp = KwpViewModel();
            if (kwp == null)
            {
                return;
            }

            uint selected = kwp.DesiredBaudRate;
            uint programBaud = FirstWakeFlashCodec.ProgrammingBaud(selected);
            string body = "This writes 0x0000-0xBFFF (49152 bytes) and erases that range.\n"
                + "It does not write the rest of the flash.\n"
                + "The programming session is at " + programBaud + ". It does not write at 9600.\n"
                + "The ident in the file must match the ECU.\n"
                + "Pin 43 has to be at +12 V, then the ECU power-cycled, before the programming wake.\n"
                + "If that wake does not answer, nothing is erased.\n"
                + "The engine is not running.";
            if (image.Length > KWP1281CalibrationRead.CalibrationSize)
            {
                body += "\nThe first 49152 bytes of the loaded file are used.";
            }

            if (App.DisplayUserPrompt("Confirm Calibration Write", body, UserPromptType.OK_CANCEL) != UserPromptResult.OK)
            {
                return;
            }

            var operation = new CalibrationWriteOperation(kwp.KWP2000CommInterface, image, kwp.KWP2000CommInterface.Kwp1281ConnectInfo, selected);
            StartFlashOperation(operation, OnWriteCalibrationCompleted, "Writing calibration 0x0000-0xBFFF.");
        }

        private void OnWriteCalibrationCompleted(Operation operation, bool success)
        {
            Dispatcher.BeginInvoke((Action)(() =>
            {
                var write = operation as CalibrationWriteOperation;
                operation.CompletedOperationEvent -= this.OnWriteCalibrationCompleted;
                string statusMessage = (write != null && !string.IsNullOrEmpty(write.ResultText))
                    ? write.ResultText
                    : (success ? "Calibration write succeeded. 49152 bytes, 0x0000-0xBFFF." : "Calibration write failed.");
                if (success)
                {
                    var flashingTime = operation.OperationElapsedTime;
                    statusMessage += "\nFlashing time was " + flashingTime.Hours.ToString("D2") + ":" + flashingTime.Minutes.ToString("D2") + ":" + flashingTime.Seconds.ToString("D2") + ".";
                }

                App.DisplayStatusMessage(statusMessage, StatusMessageType.USER);
                App.DisplayUserPrompt("Writing Calibration Complete", statusMessage, UserPromptType.OK);
                if (success)
                {
                    App.PercentOperationComplete = 100.0f;
                }

                App.CurrentOperation = null;
                App.OperationInProgress = false;
            }), null);
        }

        public ReactiveCommand WriteDiffFlashCommand
        {
            get
            {
                if (_WriteDiffFlashCommand == null)
                {
                    _WriteDiffFlashCommand = new ReactiveCommand(this.OnWriteDiffFlash);
                    _WriteDiffFlashCommand.Name = "Diff Write Flash";
                    _WriteDiffFlashCommand.Description = "Write only changed sectors of ECU flash memory with the loaded file";

                    if (App != null)
                    {
                        _WriteDiffFlashCommand.WatchConnection(App);
                        _WriteDiffFlashCommand.AddWatchedProperty(App, "OperationInProgress");
                        _WriteDiffFlashCommand.AddWatchedProperty(this, "IsMemoryLayoutOK");
                        _WriteDiffFlashCommand.AddWatchedProperty(this, "FlashMemoryImage");
                    }

                    _WriteDiffFlashCommand.CanExecuteMethod = CanExecuteWriteDiffFlashCommand;
                }

                return _WriteDiffFlashCommand;
            }
        }
        private ReactiveCommand _WriteDiffFlashCommand;

        private bool CanExecuteWriteDiffFlashCommand(List<string> reasonsDisabled)
        {
            if (RejectMe7Only(reasonsDisabled)) return false;

            byte[] image = (FlashMemoryImage != null) ? FlashMemoryImage.RawData : null;
            if (M38M59.Matches(image))
            {
                reasonsDisabled.Add("Diff write does not apply to an M3.8.x/M5.9.2 file.");
                return false;
            }

            return CanExecuteFlashConnection(reasonsDisabled, true);
        }

        private void OnWriteDiffFlash()
        {
            StartWriteFlash(WriteDiffFlashCommand, true, "Confirm Diff Write ECU Flash Memory",
                FlashConfirmationKind.WriteDiff, "Diff write");
        }

        private void OnWriteFlashCompleted(Operation operation, bool success)
        {
            // BeginInvoke so the finished dialog does not block the KWP send thread.
            Dispatcher.BeginInvoke((Action)(() =>
            {
                string statusMessage = OnWriteExternalFlashCompleted(operation, success);
                var firstWakeWrite = operation as FirstWakeFlashOperation;
                bool probe = (firstWakeWrite != null) && firstWakeWrite.ProbeStopped;

                if (success && !probe)
                {
                    var flashingTime = operation.OperationElapsedTime;
                    statusMessage += "\nFlashing time was " + flashingTime.Hours.ToString("D2") + ":" + flashingTime.Minutes.ToString("D2") + ":" + flashingTime.Seconds.ToString("D2") + ".";
                }

                App.DisplayStatusMessage(statusMessage, StatusMessageType.USER);
                App.DisplayUserPrompt(probe ? "Baud probe" : "Writing ECU Flash Memory Complete", statusMessage, UserPromptType.OK);

                if (success)
                    App.PercentOperationComplete = 100.0f;
                App.CurrentOperation = null;
                App.OperationInProgress = false;
            }), null);
        }

        public ReactiveCommand ReadEntireFlashCommand
        {
            get
            {
                if (_ReadEntireFlashCommand == null)
                {
                    _ReadEntireFlashCommand = new ReactiveCommand(this.OnReadEntireFlash);
                    _ReadEntireFlashCommand.Name = "Full Read Flash";
                    _ReadEntireFlashCommand.Description = "Read every sector of ECU flash memory";

                    if (App != null)
                    {
                        _ReadEntireFlashCommand.WatchConnection(App);
                        _ReadEntireFlashCommand.AddWatchedProperty(App, "OperationInProgress");
                        _ReadEntireFlashCommand.AddWatchedProperty(this, "IsMemoryLayoutOK");
                    }

                    _ReadEntireFlashCommand.CanExecuteMethod = CanExecuteReadEntireFlashCommand;
                }

                return _ReadEntireFlashCommand;
            }
        }
        private ReactiveCommand _ReadEntireFlashCommand;

        // Full write stays enabled without a bin so the click can open the picker (#143).
        // A held session writes 0x0000-0xBFFF. A file ident of /1/M3.8 or /1/M5.9 skips the ME7 layout.
        private bool CanExecuteWriteEntireFlashCommand(List<string> reasonsDisabled)
        {
            if (IsHeldKWP1281Session())
            {
                WriteEntireFlashCommand.Name = "Write Calibration";
                WriteEntireFlashCommand.Description = "Erase and write 0x0000-0xBFFF (49152 bytes). Not a full flash write.";
                return CanExecuteFlashConnection(reasonsDisabled, false);
            }

            byte[] image = (FlashMemoryImage != null) ? FlashMemoryImage.RawData : null;
            if (M38M59.Matches(image))
            {
                WriteEntireFlashCommand.Name = "Full Write Flash";
                var view = KwpViewModel();
                bool slow = (view != null) && (view.DesiredConnectionMethod == KWP2000Interface_ViewModel.ConnectionMethod.SlowInit);
                uint baud = (view != null) ? view.DesiredBaudRate : 0;
                WriteEntireFlashCommand.Description = M38M59Wake.Line(slow, baud) + " Erase and write the loaded file.";
                return CanExecuteFlashConnection(reasonsDisabled, false);
            }

            WriteEntireFlashCommand.Name = "Full Write Flash";
            WriteEntireFlashCommand.Description = "Write every sector of ECU flash memory with the loaded file";
            return CanExecuteFlashConnection(reasonsDisabled, true);
        }

        private bool CanExecuteReadEntireFlashCommand(List<string> reasonsDisabled)
        {
            if (IsFirstWakeKWP2000())
            {
                reasonsDisabled.Add("Read Calibration needs the KWP1281 session.");
                return false;
            }

            if (IsHeldKWP1281Session())
            {
                ReadEntireFlashCommand.Name = "Read Calibration";
                ReadEntireFlashCommand.Description = "Read 0x0000-0xBFFF (49152 bytes). Not a full flash read.";
            }
            else
            {
                ReadEntireFlashCommand.Name = "Full Read Flash";
                ReadEntireFlashCommand.Description = "Read every sector of ECU flash memory";
            }

            return CanExecuteFlashConnection(reasonsDisabled, !IsHeldKWP1281Session());
        }

        // Bootmode ignores requireMemoryLayout and uses the detected flash layout.
        private bool CanExecuteFlashConnection(List<string> reasonsDisabled, bool requireMemoryLayout)
        {
            bool result = RequireConnectedAndIdle(reasonsDisabled);
            if (App == null)
            {
                return false;
            }

            if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
            {
                if (App.CommInterface.IsConnected())
                {
                    var bootstrapInterface = App.CommInterface as BootstrapInterface;
                    if (bootstrapInterface != null && !bootstrapInterface.CanGetBootmodeFlashLayout())
                    {
                        reasonsDisabled.Add(bootstrapInterface.GetBootmodeFlashLayoutUnavailableReason()
                            ?? "Flash layout not available (BootMode).");
                        result = false;
                    }
                }

                return result;
            }

            if (requireMemoryLayout && !IsMemoryLayoutOK)
            {
                reasonsDisabled.Add("Specified memory layout is not correct");
                result = false;
            }

            if ((App.CommInterface != null)
                && (App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.KWP2000)
                && (App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.BootMode))
            {
                reasonsDisabled.Add("Not connected with KWP2000 or BootMode protocol");
                result = false;
            }

            return result;
        }

        private void OnReadEntireFlash()
        {
            //done to trigger a reload of the memory layout and cause it to revalidate
            MemoryLayoutFileName = MemoryLayoutFileName;

            if (ReadEntireFlashCommand.IsEnabled)
            {
                if (IsHeldKWP1281Session())
                {
                    if (App.DisplayUserPrompt(
                        "Confirm Calibration Read",
                        "This reads 0x0000-0xBFFF (49152 bytes).\nIt is not a full flash read.\nPin 43 is off +12 V.",
                        UserPromptType.OK_CANCEL) != UserPromptResult.OK)
                    {
                        return;
                    }

                    App.OperationInProgress = true;
                    App.PercentOperationComplete = 0.0f;
                    OnReadExternalFlashStarted(false, false, false, null, null, this.OnReadFlashCompleted);
                }
                else if (ConfirmFlashOperation("Confirm Full Read ECU Flash Memory", FlashConfirmationKind.ReadEntire))
                {
                    App.OperationInProgress = true;
                    App.PercentOperationComplete = 0.0f;

                    bool verifyRead = false;
                    int checksumSectorCount = 0;
                    if (!IsNotBootmode())
                    {
                        verifyRead = chkVerifyRead.IsChecked == true;
                    }
                    else if (IsBottomBootFirstBlock())
                    {
                        verifyRead = true;
                        if (chkVerifyRead.IsChecked != true)
                        {
                            if ((FlashMemoryLayout == null) || (FlashMemoryLayout.SectorSizes == null) || (FlashMemoryLayout.SectorSizes.Count < 4))
                            {
                                verifyRead = false;
                            }
                            else
                            {
                                checksumSectorCount = 4;
                            }
                        }
                    }

                    OnReadExternalFlashStarted(false, false, verifyRead, FlashMemoryImage.RawData, FlashMemoryLayout, this.OnReadFlashCompleted, checksumSectorCount);
                }
            }
        }

        public ReactiveCommand ReadDiffFlashCommand
        {
            get
            {
                if (_ReadDiffFlashCommand == null)
                {
                    _ReadDiffFlashCommand = new ReactiveCommand(this.OnReadDiffFlash);
                    _ReadDiffFlashCommand.Name = "Diff Read Flash";
                    _ReadDiffFlashCommand.Description = "Read only changed sectors of ECU flash memory, using the loaded file to skip matching sectors";

                    if (App != null)
                    {
                        _ReadDiffFlashCommand.WatchConnection(App);
                        _ReadDiffFlashCommand.AddWatchedProperty(App, "OperationInProgress");
                        _ReadDiffFlashCommand.AddWatchedProperty(this, "IsFlashFileOK");
                        _ReadDiffFlashCommand.AddWatchedProperty(this, "IsMemoryLayoutOK");
                    }

                    _ReadDiffFlashCommand.CanExecuteMethod = delegate (List<string> reasonsDisabled)
                    {
                        return CanExecuteReadDiffFlashCommand(reasonsDisabled);
                    };
                }

                return _ReadDiffFlashCommand;
            }
        }
        private ReactiveCommand _ReadDiffFlashCommand;

        private bool CanExecuteReadDiffFlashCommand(List<string> reasonsDisabled)
        {
            if (App == null)
            {
                reasonsDisabled.Add("Internal program error");
                return false;
            }

            if (RejectMe7Only(reasonsDisabled)) return false;

            if (App.CommInterface != null && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
            {
                if (!IsFlashFileOK)
                {
                    reasonsDisabled.Add("Specified flash file is not correct");
                    return false;
                }

                return CanExecuteFlashConnection(reasonsDisabled, false);
            }

            bool result = true;

            if (!IsMemoryLayoutOK)
            {
                reasonsDisabled.Add("Specified memory layout is not correct");
                result = false;
            }

            if (!IsFlashFileOK)
            {
                reasonsDisabled.Add("Specified flash file is not correct");
                result = false;
            }

            if (!App.CommInterface.IsConnected())
            {
                reasonsDisabled.Add("Not connected to ECU");
                result = false;
            }

            if (App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.KWP2000)
            {
                reasonsDisabled.Add("Not connected with KWP2000 protocol");
                result = false;
            }

            if (App.OperationInProgress)
            {
                reasonsDisabled.Add("Another operation is in progress");
                result = false;
            }

            return result;
        }

        private void OnReadDiffFlash()
        {
            //done to trigger a reload of the memory layout and flash files and cause them to revalidate
            FileNameToFlash = FileNameToFlash;
            MemoryLayoutFileName = MemoryLayoutFileName;

            if (ReadDiffFlashCommand.IsEnabled)
            {
                if (ConfirmFlashOperation("Confirm Diff Read ECU Flash Memory", FlashConfirmationKind.ReadDiff))
                {
                    LogLoadedFlashFile("Diff read");
                    App.OperationInProgress = true;
                    App.PercentOperationComplete = 0.0f;

                    OnReadExternalFlashStarted(true, true, true, FlashMemoryImage.RawData, FlashMemoryLayout, this.OnReadFlashCompleted);
                }
            }
        }

        private void OnReadFlashCompleted(Operation operation, bool success)
        {
            // BeginInvoke so the finished dialog does not block the KWP send thread.
            Dispatcher.BeginInvoke((Action)(() =>
            {
                var readFlashOperation = operation as ReadExternalFlashOperation;

                operation.CompletedOperationEvent -= this.OnReadFlashCompleted;

                MemoryImage readMemory = null;
                success = OnReadExternalFlashCompleted(operation, success, out readMemory);

                bool calibrationRead = operation is KWP1281CalibrationReadOperation;

                if (success)
                {
                    success = SaveECUFlashFile(readMemory, calibrationRead);
                }

                string statusMessage = "";

                if (success)
                {
                    var readingTime = operation.OperationElapsedTime;
                    string elapsed = readingTime.Hours.ToString("D2") + ":" + readingTime.Minutes.ToString("D2") + ":" + readingTime.Seconds.ToString("D2");
                    statusMessage = calibrationRead
                        ? "Calibration read succeeded in: " + elapsed + ". 49152 bytes, 0x0000-0xBFFF. Not a full flash image."
                        : "Reading ECU flash memory succeeded in: " + elapsed + ".";
                }
                else if (calibrationRead)
                {
                    statusMessage = "Calibration read failed.";
                }
                else
                {
                    statusMessage = (readFlashOperation?.WasCancelled == true) ? "Reading ECU flash memory cancelled." : "Reading ECU flash memory failed.";
                }

                App.DisplayStatusMessage(statusMessage, StatusMessageType.USER);
                App.DisplayUserPrompt(calibrationRead ? "Calibration Read Finished" : "Reading ECU Flash Memory Finished", statusMessage, UserPromptType.OK);

                // Clear operation state before showing the modal so user can cancel/close/disconnect
                // while the completion dialog is open (e.g. after a write failure).
                if (success)
                    App.PercentOperationComplete = 100.0f;
                App.CurrentOperation = null;
                App.OperationInProgress = false;
            }), null);
        }

        private bool SaveECUFlashFile(MemoryImage readMemory, bool calibration = false)
        {
            //save the read data
            var dialog = new SaveFileDialog();
            dialog.DefaultExt = FLASH_FILE_EXT;//gets long extensions to work properly when they are added to a filename when saved
            dialog.Filter = FLASH_FILE_FILTER;
            dialog.AddExtension = true;
            dialog.OverwritePrompt = true;
            dialog.Title = calibration ? "Save Calibration Read" : "Select Where to Save Read Flash File";

            if (App.ShowFileDialog(dialog, FileNameToFlash) == true)
            {
                if (readMemory.SaveToFile(dialog.FileName))
                {
                    App.DisplayStatusMessage((calibration ? "Saved calibration to: " : "Saved ECU flash memory to: ") + dialog.FileName, StatusMessageType.USER);
                }
                else
                {
                    App.DisplayStatusMessage((calibration ? "Failed to save calibration to file" : "Failed to save ECU flash memory to file"), StatusMessageType.USER);
                }
            }
            else
            {
                App.DisplayStatusMessage(calibration ? "Not saving the calibration because the save was cancelled." : "Not saving ECU flash memory because user cancelled", StatusMessageType.USER);
            }

            return true;
        }

        internal const string ProgrammingFlagClearBlockList = "0x804000-0x805FFF, 0x806000-0x807FFF, and 0x808000-0x80FFFF";

        public ReactiveCommand ChecksumRestOfFirst64KCommand
        {
            get
            {
                if (_ChecksumRestOfFirst64KCommand == null)
                {
                    var command = new ReactiveCommand(this.OnChecksumRestOfFirst64K);
                    command.Name = "Checksum 8K+8K+32K";
                    command.Description = "Checksum " + ProgrammingFlagClearBlockList + " from the loaded flash file, or read those blocks from the ECU.";

                    if (App != null)
                    {
                        command.WatchConnection(App);
                        command.AddWatchedProperty(App, "OperationInProgress");
                    }

                    command.CanExecuteMethod = CanExecuteChecksumRestOfFirst64KCommand;
                    _ChecksumRestOfFirst64KCommand = command;
                }

                return _ChecksumRestOfFirst64KCommand;
            }
        }
        private ReactiveCommand _ChecksumRestOfFirst64KCommand;

        private const string ProgrammingFlagClearReadStatus = "Reading 0x804000-0x80FFFF as 8KB, 8KB, and 32KB.";
        private const string ProgrammingFlagClearStatus = "Checksumming 0x804000-0x80FFFF as 8KB, 8KB, and 32KB.";
#if DEBUG
        private void AddDebugFlashButtons()
        {
            FlashActionGrid.RowDefinitions.Add(new RowDefinition());
            AddDebugFlashButton(CheckIfFlashMatchesCommand, 0);
            AddDebugFlashButton(ChecksumRestOfFirst64KCommand, 1);
        }

        private void AddDebugFlashButton(ReactiveCommand command, int column)
        {
            var button = new Button();
            button.SetResourceReference(FrameworkElement.StyleProperty, "ReactiveCommandButtonStyle");
            button.Command = command;
            Grid.SetColumn(button, column);
            Grid.SetRow(button, 2);
            FlashActionGrid.Children.Add(button);
        }
#endif

        private void OnChecksumRestOfFirst64K()
        {
            string prompt = "Checksum 3 blocks:\n" + ProgrammingFlagClearBlockList + ".\n\n"
                + "0x800000-0x803FFF is not checksummed.\nNo block from 0x810000 on is checksummed.\n\n"
                + "Read checksum data from a flash file?\n\n"
                + "Yes: use a flash file.\n"
                + "No: read the blocks from the ECU.\n"
                + "Cancel: do nothing.";
            UserPromptResult choice = App.DisplayUserPrompt("Checksum 8K+8K+32K", prompt, UserPromptType.YES_NO_CANCEL);
            if ((choice != UserPromptResult.YES) && (choice != UserPromptResult.NO))
            {
                return;
            }

            TryStartProgrammingFlagClear(null, choice == UserPromptResult.YES);
        }

        internal bool TryStartProgrammingFlagClear(Action<bool> afterComplete, bool useFile)
        {
            List<MemoryImage> blocks;
            if (useFile)
            {
                if ((FlashMemoryImage == null) || (FlashMemoryImage.RawData == null))
                {
                    if (!TryChooseFlashFile())
                    {
                        return false;
                    }
                }

                if (!IsFlashFileOK)
                {
                    App.DisplayStatusMessage(this["FileNameToFlash"] ?? "Specified flash file is not correct.", StatusMessageType.USER);
                    return false;
                }

                if (!TryGetProgrammingFlagClearFileBlocks(out blocks))
                {
                    App.DisplayStatusMessage("Pick the matching bottom-boot layout on the Flashing tab.", StatusMessageType.USER);
                    return false;
                }
            }
            else
            {
                blocks = new List<MemoryImage>
                {
                    new MemoryImage(0x2000, 0x804000),
                    new MemoryImage(0x2000, 0x806000),
                    new MemoryImage(0x8000, 0x808000)
                };
            }

            var kwpViewModel = App.CommInterfaceViewModel as KWP2000Interface_ViewModel;
            if (kwpViewModel == null)
            {
                App.DisplayStatusMessage("Checksumming the flash blocks requires a KWP2000 connection.", StatusMessageType.USER);
                return false;
            }

            mProgrammingFlagClearFileFallback = false;
            mProgrammingFlagClearBlocks = blocks;
            mAfterProgrammingFlagClear = afterComplete;
            if (useFile)
            {
                string loadedFile = String.IsNullOrEmpty(FileNameToFlash) ? "the loaded flash file" : FileNameToFlash;
                StartProgrammingFlagChecksum(kwpViewModel, "Checksumming " + loadedFile + ".");
            }
            else
            {
                StartProgrammingFlagRead(kwpViewModel);
            }

            return true;
        }

        private static SecurityAccessAction.SecurityAccessSettings GetSecuritySettings(KWP2000Interface_ViewModel kwpViewModel)
        {
            var security = new SecurityAccessAction.SecurityAccessSettings();
            security.RequestSeed = kwpViewModel.SeedRequest;
            security.SupportSpecialKey = kwpViewModel.ShouldSupportSpecialKey;
            security.UseExtendedSeedRequest = kwpViewModel.ShouldUseExtendedSeedRequest;
            return security;
        }

        private bool TryGetProgrammingFlagClearFileBlocks(out List<MemoryImage> blocks)
        {
            blocks = null;

            if (!IsBottomBootFirstBlock() || FlashMemoryImage == null || FlashMemoryImage.RawData == null)
            {
                return false;
            }

            var sectorImages = new List<MemoryImage>(MemoryUtils.SplitMemoryImageIntoSectors(FlashMemoryImage.RawData, FlashMemoryLayout));
            if (sectorImages.Count < 4
                || sectorImages[1].StartAddress != 0x804000 || sectorImages[1].Size != 0x2000
                || sectorImages[2].StartAddress != 0x806000 || sectorImages[2].Size != 0x2000
                || sectorImages[3].StartAddress != 0x808000 || sectorImages[3].Size != 0x8000)
            {
                return false;
            }

            blocks = sectorImages.GetRange(1, 3);
            return true;
        }

        private Action<bool> mAfterProgrammingFlagClear;
        private List<MemoryImage> mProgrammingFlagClearBlocks;
        private bool mProgrammingFlagClearFileFallback;

        private void StartProgrammingFlagRead(KWP2000Interface_ViewModel kwpViewModel)
        {
            var read = new ReadFlashBlocksOperation(kwpViewModel.KWP2000CommInterface, kwpViewModel.DesiredBaudRates, GetSecuritySettings(kwpViewModel), mProgrammingFlagClearBlocks);
            StartFlashOperation(read, this.ProgrammingFlagClearReadCompleted, ProgrammingFlagClearReadStatus);
        }

        private void StartProgrammingFlagChecksum(KWP2000Interface_ViewModel kwpViewModel, string status)
        {
            var operation = new ChecksumFlashBlocksOperation(kwpViewModel.KWP2000CommInterface, kwpViewModel.DesiredBaudRates, GetSecuritySettings(kwpViewModel), mProgrammingFlagClearBlocks);
            StartFlashOperation(operation, this.ChecksumRestOfFirst64KCompleted, status);
        }

        private void ProgrammingFlagClearReadCompleted(Operation operation, bool success)
        {
            Dispatcher.Invoke((Action)(() =>
            {
                operation.CompletedOperationEvent -= this.ProgrammingFlagClearReadCompleted;

                var kwpViewModel = App.CommInterfaceViewModel as KWP2000Interface_ViewModel;
                if (success && (kwpViewModel != null) && (mProgrammingFlagClearBlocks != null))
                {
                    StartProgrammingFlagChecksum(kwpViewModel, "Checksumming the sectors just read from the ECU.");
                    return;
                }

                var read = operation as ReadFlashBlocksOperation;
                List<MemoryImage> fileBlocks;
                if ((read != null) && read.UploadRefused && !mProgrammingFlagClearFileFallback && TryGetProgrammingFlagClearFileBlocks(out fileBlocks) && (kwpViewModel != null))
                {
                    mProgrammingFlagClearFileFallback = true;
                    mProgrammingFlagClearBlocks = fileBlocks;
                    string loadedFile = String.IsNullOrEmpty(FileNameToFlash) ? "the loaded flash file" : FileNameToFlash;
                    App.DisplayStatusMessage("The ECU refused the upload. Checksumming " + loadedFile + ".", StatusMessageType.USER);
                    StartProgrammingFlagChecksum(kwpViewModel, ProgrammingFlagClearStatus);
                    return;
                }

                if ((read != null) && read.UploadRefused)
                {
                    FinishProgrammingFlagClear(false, "The ECU refused the upload. Load a matching flash file, or use Diff Read, or bootmode.");
                    return;
                }

                FinishProgrammingFlagClear(false, "Could not read sectors 1, 2, and 3 from the ECU.");
            }));
        }

        private void ChecksumRestOfFirst64KCompleted(Operation operation, bool success)
        {
            Dispatcher.Invoke((Action)(() =>
            {
                operation.CompletedOperationEvent -= this.ChecksumRestOfFirst64KCompleted;

                if (success)
                {
                    FinishProgrammingFlagClear(true, "The 8KB, 8KB, and 32KB checksums matched.");
                    return;
                }

                var checksum = operation as ChecksumFlashBlocksOperation;
                if ((checksum != null) && checksum.RoutineUnavailable)
                {
                    FinishProgrammingFlagClear(false, "The ECU refused the checksum. A flash file cannot clear this. Use Diff Read, or bootmode.");
                    return;
                }

                if ((checksum != null) && checksum.ReportedMismatch)
                {
                    FinishProgrammingFlagClear(false, "The 8KB, 8KB, and 32KB checksums did not all match.");
                    return;
                }

                FinishProgrammingFlagClear(false, "The ECU stopped answering before the checksums.");
            }));
        }

        private void FinishProgrammingFlagClear(bool success, string message)
        {
            App.OperationInProgress = false;

            Action<bool> after = mAfterProgrammingFlagClear;
            mAfterProgrammingFlagClear = null;
            mProgrammingFlagClearFileFallback = false;

            App.DisplayStatusMessage(message + (success && (after == null) ? " Key-cycle before reading DTCs again." : ""), StatusMessageType.USER);
            after?.Invoke(success);
        }

        private bool CanExecuteChecksumRestOfFirst64KCommand(List<string> reasonsDisabled)
        {
            if (App == null)
            {
                reasonsDisabled.Add("Internal program error");
                return false;
            }

            bool result = true;

            if (!App.CommInterface.IsConnected())
            {
                reasonsDisabled.Add("Not connected to ECU");
                result = false;
            }

            if (App.CommInterface.CurrentProtocol != CommunicationInterface.Protocol.KWP2000)
            {
                reasonsDisabled.Add("Requires a KWP2000 connection");
                result = false;
            }

            if (App.OperationInProgress)
            {
                reasonsDisabled.Add("Another operation is in progress");
                result = false;
            }

            return result;
        }

        private bool IsBottomBootFirstBlock()
        {
            return FlashMemoryLayout != null
                && FlashMemoryLayout.SectorSizes != null
                && FlashMemoryLayout.SectorSizes.Count > 1
                && FlashMemoryLayout.BaseAddress == ChecksumFlashBlocksOperation.SectorAddress
                && FlashMemoryLayout.SectorSizes[0] == ChecksumFlashBlocksOperation.SectorSize;
        }

        private bool IsBootmodeChipVerify()
        {
            return App.CommInterface != null
                && App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode
                && App.CommInterface.IsConnected();
        }

        private void CheckIfFlashMatches()
        {
            if (IsBootmodeChipVerify())
            {
                CheckIfFlashMatchesBootmode();
                return;
            }

            var KWP2000CommViewModel = App.CommInterfaceViewModel as KWP2000Interface_ViewModel;

            if (KWP2000CommViewModel == null)
            {
                App.DisplayStatusMessage("Checking if flash matches flash file requires a KWP2000 connection.", StatusMessageType.USER);
                return;
            }

            var sectors = new List<MemoryImage>(MemoryUtils.SplitMemoryImageIntoSectors(FlashMemoryImage.RawData, FlashMemoryLayout));
            var operation = new ChecksumFlashBlocksOperation(KWP2000CommViewModel.KWP2000CommInterface, KWP2000CommViewModel.DesiredBaudRates, GetSecuritySettings(KWP2000CommViewModel), sectors);
            StartFlashOperation(operation, this.CheckIfFlashMatchesOperationCompleted, BootmodeVerifyFlashOperation.UserStatus);
        }

        private void CheckIfFlashMatchesBootmode()
        {
            BootstrapInterface bootstrap;
            MemoryLayout layout;
            if (!TryGetBootmodeLayoutAndUpdateUI(out bootstrap, out layout, "verify"))
            {
                return;
            }

            byte[] image = FlashMemoryImage != null ? FlashMemoryImage.RawData : null;
            if ((image == null) || ((uint)image.Length != layout.Size))
            {
                App.DisplayStatusMessage(BootmodeVerifyFlashOperation.LengthMessage(layout.Size, image), StatusMessageType.USER);
                return;
            }

            var operation = new BootmodeVerifyFlashOperation(bootstrap, layout, image);
            StartFlashOperation(operation, this.CheckIfFlashMatchesOperationCompleted, BootmodeVerifyFlashOperation.UserStatus);
        }

        private void CheckIfFlashMatchesOperationCompleted(Operation operation, bool success)
        {
            // BeginInvoke so the finished dialog does not block the KWP send thread.
            Dispatcher.BeginInvoke((Action)(() =>
            {
                string statusMessage = BootmodeVerifyFlashOperation.ResultMessage(success);

                operation.CompletedOperationEvent -= this.CheckIfFlashMatchesOperationCompleted;

                App.PercentOperationComplete = 100.0f;

                App.DisplayStatusMessage(statusMessage, StatusMessageType.USER);
                App.DisplayUserPrompt("Checking If Flash Matches Complete", statusMessage, UserPromptType.OK);

                App.OperationInProgress = false;
            }), null);
        }

        private void OnWriteExternalFlashStarted(byte[] flashMemoryImage, MemoryLayout flashMemoryLayout, Operation.CompletedOperationDelegate onOperationComplete, bool diffWrite, bool verify)
        {
            if (App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
            {
                OnWriteExternalFlashStarted_Bootmode(flashMemoryImage, flashMemoryLayout, onOperationComplete, diffWrite, verify);
            }
            else
            {
                OnWriteExternalFlashStarted_KWP2000(flashMemoryImage, flashMemoryLayout, onOperationComplete, diffWrite, verify);
            }
        }

        private void OnWriteExternalFlashStarted_Bootmode(byte[] flashMemoryImage, MemoryLayout flashMemoryLayout, Operation.CompletedOperationDelegate onOperationComplete, bool diffWrite, bool verify)
        {
            BootstrapInterface bootstrap;
            MemoryLayout layout;
            if (!TryGetBootmodeLayoutAndUpdateUI(out bootstrap, out layout, "write"))
            {
                return;
            }

            var writeSettings = new BootmodeWriteExternalFlashOperation.BootmodeWriteExternalFlashSettings();
            writeSettings.Variant = InferBootmodeVariantFromLayout(layout);
            writeSettings.FlashMemoryLayout = layout;
            writeSettings.SkipMatchingSectors = diffWrite;
            writeSettings.VerifyWrittenData = verify;

            var sectorImages = MemoryUtils.SplitMemoryImageIntoSectors(flashMemoryImage, layout);

            var operation = new BootmodeWriteExternalFlashOperation(bootstrap, writeSettings, sectorImages);
            StartFlashOperation(operation, onOperationComplete, "Writing ECU flash memory (bootmode).");
        }

        private void OnWriteExternalFlashStarted_KWP2000(byte[] flashMemoryImage, MemoryLayout flashMemoryLayout, Operation.CompletedOperationDelegate onOperationComplete, bool diffWrite, bool verify)
        {
            var kwp = KwpViewModel();
            var operation = KwpFullWrite.Create(kwp.KWP2000CommInterface, flashMemoryImage, kwp.DesiredBaudRate, kwp.DesiredBaudRates, flashMemoryLayout, diffWrite, verify, GetSecuritySettings(kwp));
            StartFlashOperation(operation, onOperationComplete, "Writing ECU flash memory.");
        }

        private string OnWriteExternalFlashCompleted(Operation operation, bool success)
        {
            string statusMesage = "";

            var firstWakeWrite = operation as FirstWakeFlashOperation;
            if (firstWakeWrite != null)
            {
                if (!string.IsNullOrEmpty(firstWakeWrite.ResultText))
                {
                    return firstWakeWrite.ResultText;
                }

                return success ? "Writing ECU flash memory succeeded." : "Writing ECU flash memory failed.";
            }

            var bootmodeWrite = operation as BootmodeWriteExternalFlashOperation;
            if (bootmodeWrite != null)
            {
                if (success)
                {
                    int numSectors = bootmodeWrite.NumSectors;
                    int numSuccessfullyFlashedSectors = bootmodeWrite.NumSuccessfullyFlashedSectors;
                    statusMesage = "Writing ECU flash memory succeeded. Wrote " + numSuccessfullyFlashedSectors + " of " + numSectors + " sectors in flash memory.";
                }
                else
                {
                    statusMesage = "Writing ECU flash memory failed.";
                }
                return statusMesage;
            }

            var writeOperation = (WriteExternalFlashOperation)operation;
            if (success)
            {
                int numSectors = writeOperation.NumSectors;
                int numSuccessfullyFlashedSectors = writeOperation.NumSuccessfullyFlashedSectors;

                statusMesage = "Writing ECU flash memory succeeded. Wrote " + numSuccessfullyFlashedSectors + " of " + numSectors + " sectors in flash memory."
                    + "\n" + KWP2000RamProgramIdent.WriteSuccessAdvice;
            }
            else
            {
                if (writeOperation.WasFailureCausedByPreviousIncompleteDownload)
                {
                    statusMesage = "Writing ECU flash memory failed because a previous programming operation was incomplete. Please reconnect and retry."
                        + " Do not power cycle.";
                }
                else
                {
                    statusMesage = "Writing ECU flash memory failed."
                        + "\n" + KWP2000RamProgramIdent.WriteFailureAdvice;
                }
            }

            return statusMesage;
        }

        private static BootstrapInterface.ECUFlashVariant InferBootmodeVariantFromLayout(MemoryLayout layout)
        {
            if (layout == null) return BootstrapInterface.ECUFlashVariant.ME7;
            // ME7: 0x800000, Simos3/EDC15: 0x400000
            return layout.BaseAddress == 0x400000 ? BootstrapInterface.ECUFlashVariant.Simos3 : BootstrapInterface.ECUFlashVariant.ME7;
        }

        /// <summary>Gets bootmode layout via GetBootmodeFlashLayout and updates UI. Returns false on failure.</summary>
        private bool TryGetBootmodeLayoutAndUpdateUI(out BootstrapInterface bootstrap, out MemoryLayout layout, string operationLabel)
        {
            bootstrap = null;
            layout = null;
            bootstrap = App.CommInterface as BootstrapInterface;
            if (bootstrap == null)
            {
                App.DisplayStatusMessage($"Failed to get bootstrap interface for flash {operationLabel}.", StatusMessageType.USER);
                App.OperationInProgress = false;
                return false;
            }
            App.DisplayStatusMessage("Loading flash driver for device identification...", StatusMessageType.USER);
            string errorMessage;
            if (!bootstrap.GetBootmodeFlashLayout(out layout, out errorMessage))
            {
                App.DisplayStatusMessage(errorMessage ?? "Cannot auto-detect flash layout.", StatusMessageType.USER);
                App.OperationInProgress = false;
                return false;
            }
            ApplyBootmodeDetection(bootstrap.LastKnownFlashDeviceID, layout);
            layout = FlashMemoryLayout;
            return true;
        }

        /// <summary>Returns baseImage if valid for layout, otherwise allocates layout.Size bytes filled with 0xFF.</summary>
        private static byte[] PrepareReadImage(byte[] baseImage, MemoryLayout layout)
        {
            if ((baseImage != null) && (baseImage.Length == layout.Size))
            {
                return baseImage;
            }
            var buffer = new byte[layout.Size];
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = 0xFF;
            }
            return buffer;
        }

        /// <summary>Wires completion, sets operation state, displays message, and starts the operation.</summary>
        private void LogLoadedFlashFile(string operation)
        {
            App.DisplayStatusMessage(operation + " loaded file: " + FileNameToFlash, StatusMessageType.LOG);
        }

        private void StartFlashOperation(Operation operation, Operation.CompletedOperationDelegate onComplete, string statusMessage)
        {
            operation.CompletedOperationEvent += onComplete;
            App.CurrentOperation = operation;
            App.OperationInProgress = true;
            App.PercentOperationComplete = 0.0f;
            App.DisplayStatusMessage(statusMessage, StatusMessageType.USER);
            operation.Start();
        }

        private void OnReadExternalFlashStarted(bool checkIfReadRequired, bool onlyReadRequiredSectors, bool shouldVerifyReadData, byte[] baseImage, MemoryLayout flashLayout, Operation.CompletedOperationDelegate operationCompletedDel, int checksumSectorCount = 0)
        {
            if (App.CommInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode)
            {
                OnReadExternalFlashStarted_Bootmode(baseImage, onlyReadRequiredSectors, shouldVerifyReadData, operationCompletedDel);
            }
            else
            {
                OnReadExternalFlashStarted_KWP2000(checkIfReadRequired, onlyReadRequiredSectors, shouldVerifyReadData, baseImage, flashLayout, operationCompletedDel, checksumSectorCount);
            }
        }

        private void OnReadExternalFlashStarted_Bootmode(byte[] baseImage, bool skipMatchingSectors, bool verifyReadData, Operation.CompletedOperationDelegate operationCompletedDel)
        {
            BootstrapInterface bootstrap;
            MemoryLayout layout;
            if (!TryGetBootmodeLayoutAndUpdateUI(out bootstrap, out layout, "read"))
            {
                return;
            }

            var readImage = PrepareReadImage(baseImage, layout);
            var sectorImages = MemoryUtils.SplitMemoryImageIntoSectors(readImage, layout);

            var settings = new BootmodeReadExternalFlashOperation.BootmodeReadExternalFlashSettings();
            settings.Variant = InferBootmodeVariantFromLayout(layout);
            settings.StartAddress = layout.BaseAddress;
            settings.Size = (uint)layout.Size;
            settings.SkipMatchingSectors = skipMatchingSectors;
            settings.VerifyReadData = verifyReadData;

            var operation = new BootmodeReadExternalFlashOperation(bootstrap, settings, sectorImages);
            StartFlashOperation(operation, operationCompletedDel, "Reading ECU flash memory via BootMode.");
        }

        private void OnReadExternalFlashStarted_KWP2000(bool checkIfReadRequired, bool onlyReadRequiredSectors, bool shouldVerifyReadData, byte[] baseImage, MemoryLayout flashLayout, Operation.CompletedOperationDelegate operationCompletedDel, int checksumSectorCount = 0)
        {
            var kwp = KwpViewModel();
            if (IsHeldKWP1281Session())
            {
                var calibrationRead = new KWP1281CalibrationReadOperation(kwp.KWP2000CommInterface);
                StartFlashOperation(calibrationRead, operationCompletedDel, "Reading calibration 0x0000-0xBFFF. This is not a full flash read.");
                return;
            }

            if (flashLayout == null)
            {
                App.DisplayStatusMessage("Memory layout is required for read. Select a layout file (KWP2000) or use BootMode for auto-detect.", StatusMessageType.USER);
                App.OperationInProgress = false;
                return;
            }

            var readImage = PrepareReadImage(baseImage, flashLayout);
            var sectorImages = MemoryUtils.SplitMemoryImageIntoSectors(readImage, flashLayout);

            var settings = new ReadExternalFlashOperation.ReadExternalFlashSettings();
            settings.CheckIfSectorReadRequired = checkIfReadRequired;
            settings.OnlyReadNonMatchingSectors = onlyReadRequiredSectors;
            settings.VerifyReadData = shouldVerifyReadData;
            settings.ChecksumSectorCount = checksumSectorCount;
            settings.SecuritySettings = GetSecuritySettings(kwp);

            var operation = new ReadExternalFlashOperation(kwp.KWP2000CommInterface, kwp.DesiredBaudRates, settings, sectorImages);
            StartFlashOperation(operation, operationCompletedDel, "Reading ECU flash memory.");
        }

        private bool OnReadExternalFlashCompleted(Operation operation, bool success, out MemoryImage readMemory)
        {
            readMemory = null;

            if (success)
            {
                // Handle BootMode operation
                var bootmodeOperation = operation as BootmodeReadExternalFlashOperation;
                if (bootmodeOperation != null)
                {
                    readMemory = bootmodeOperation.mReadFlashMemory;
                    return readMemory != null;
                }

                var calibrationRead = operation as KWP1281CalibrationReadOperation;
                if (calibrationRead != null)
                {
                    if (success && (calibrationRead.Calibration != null))
                    {
                        readMemory = new MemoryImage(calibrationRead.Calibration, 0);
                        return true;
                    }

                    return false;
                }

                // Handle KWP2000 operation
                var readFlashOperation = operation as ReadExternalFlashOperation;
                if (readFlashOperation != null)
                {
                    //we only want the data out of the memory images read, since we already know which memory layout is being used
                    var readSectorData = new List<byte[]>();
                    foreach (var sector in readFlashOperation.FlashBlockList)
                    {
                        readSectorData.Add(sector.RawData);
                    }

                    if (!MemoryUtils.CombineMemorySectorsIntoImage(readSectorData, FlashMemoryLayout, out readMemory))
                    {
                        App.DisplayStatusMessage("Failed to combine memory sectors into one memory image", StatusMessageType.USER);
                        return false;
                    }
                    return true;
                }

                // Neither bootmode nor KWP2000 operation
                App.DisplayStatusMessage("Unknown operation type for flash read completion", StatusMessageType.USER);
                return false;
            }

            return false;
        }

        public MemoryImage FlashMemoryImage
        {
            get
            {
                return _FlashMemoryImage;
            }
            private set
            {
                if (_FlashMemoryImage != value)
                {
                    _FlashMemoryImage = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("FlashMemoryImage"));
                }
            }
        }
        private MemoryImage _FlashMemoryImage;

        public MemoryLayout FlashMemoryLayout
        {
            get
            {
                return _FlashMemoryLayout;
            }
            private set
            {
                if (_FlashMemoryLayout != value)
                {
                    _FlashMemoryLayout = value;

                    OnPropertyChanged(new PropertyChangedEventArgs("FlashMemoryLayout"));
                    OnPropertyChanged(new PropertyChangedEventArgs("IsVerifyReadEnabled"));
                }
            }
        }
        private MemoryLayout _FlashMemoryLayout;

        private enum FlashConfirmationKind
        {
            CheckIfFlashMatches,
            ReadEntire,
            ReadDiff,
            WriteEntire,
            WriteDiff,
        }

        private const string Me75BenchPin121Note = KWP2000SettingsDefaults.Me75Pin121Hint;

        private bool ConfirmFlashOperation(string title, FlashConfirmationKind kind)
        {
            return App.DisplayUserPrompt(title, BuildFlashConfirmationMessage(kind, App.CommInterface), UserPromptType.OK_CANCEL) == UserPromptResult.OK;
        }

        private static string BuildFlashConfirmationMessage(FlashConfirmationKind kind, CommunicationInterface commInterface)
        {
            var lines = new List<string>();

            switch (kind)
            {
                case FlashConfirmationKind.CheckIfFlashMatches:
                    lines.Add("If you are ready to check if flash matches, confirm the following things:");
                    lines.Add("1) You have loaded a valid file and memory layout for the ECU.");
                    lines.Add("2) The engine is not running.");
                    if ((commInterface != null) && (commInterface.CurrentProtocol == CommunicationInterface.Protocol.BootMode))
                    {
                        lines.Add("Each sector is checksummed on the ECU. The sector bytes are not read.");
                    }
                    break;

                case FlashConfirmationKind.ReadEntire:
                    lines.Add("If you are ready to read, confirm the following things:");
                    lines.Add("1) You have loaded a valid memory layout for the ECU.");
                    lines.Add("2) The engine is not running.");
                    lines.Add("Note: Some non-standard flash memory chips may prevent reading the flash memory.");
                    AddMe75BenchPin121NoteIfKwp(lines, commInterface);
                    break;

                case FlashConfirmationKind.ReadDiff:
                    lines.Add("If you are ready to read, confirm the following things:");
                    lines.Add("1) You have loaded a valid file and memory layout for the ECU.");
                    lines.Add("2) The engine is not running.");
                    lines.Add("Note: Diff read will only read sectors that differ from the loaded file.");
                    lines.Add("Note: Some non-standard flash memory chips may prevent reading the flash memory.");
                    AddMe75BenchPin121NoteIfKwp(lines, commInterface);
                    break;

                case FlashConfirmationKind.WriteEntire:
                    AddWriteChecklistLines(lines, includeCommercialDisclaimer: false);
                    lines.Add("Note: Some non-standard flash memory chips may prevent writing the flash memory.");
                    AddMe75BenchPin121NoteIfKwp(lines, commInterface);
                    break;

                case FlashConfirmationKind.WriteDiff:
                    AddWriteChecklistLines(lines, includeCommercialDisclaimer: true);
                    lines.Add("Note: Some non-standard flash memory chips may prevent writing the flash memory.");
                    AddMe75BenchPin121NoteIfKwp(lines, commInterface);
                    break;

                default:
                    Debug.Fail("Unknown FlashConfirmationKind");
                    break;
            }

            AddConfirmationFooter(lines);
            return JoinConfirmationLines(lines);
        }

        private static string JoinConfirmationLines(IEnumerable<string> lines)
        {
            return string.Join(Environment.NewLine, lines);
        }

        private static void AddConfirmationFooter(List<string> lines)
        {
            lines.Add(string.Empty);
            lines.Add("Click OK to confirm, otherwise Cancel.");
        }

        private static void AddWriteChecklistLines(List<string> lines, bool includeCommercialDisclaimer)
        {
            lines.Add("If you are ready to write, confirm the following things:");
            lines.Add("1) You have loaded a valid file and memory layout for the ECU (top-boot vs bottom-boot must match the flash chip).");
            lines.Add("2) The engine is not running.");
            lines.Add("3) Battery voltage is at least 12 volts.");
            lines.Add("4) It is OK the ECU adaptation channels will be reset to defaults");
            lines.Add("5) Flashing process can run uninterrupted until complete.");
            lines.Add("6) You agree to release Nefarious Motorsports Inc from all liability.");
            if (includeCommercialDisclaimer)
            {
                lines.Add("7) You agree to not use this tool commercially, as the nefmoto karma gods shall smite you if you do.");
            }
        }

        private KWP2000Interface_ViewModel KwpViewModel()
        {
            return App?.CommInterfaceViewModel as KWP2000Interface_ViewModel;
        }

        private bool IsFirstWakeKWP2000()
        {
            return KwpViewModel()?.IsFirstWakeKWP2000() == true;
        }

        private bool IsHeldKWP1281Session()
        {
            return KwpViewModel()?.IsHeldKWP1281Session() == true;
        }

        private bool RejectMe7Only(List<string> reasonsDisabled)
        {
            if (!IsFirstWakeKWP2000() && !IsHeldKWP1281Session())
                return false;

            reasonsDisabled.Add("Did not detect ME7.");
            return true;
        }

        private static void AddMe75BenchPin121NoteIfKwp(List<string> lines, CommunicationInterface commInterface)
        {
            var kwp = commInterface as KWP2000Interface;
            if ((kwp != null) && (kwp.IsFirstWakeKWP2000() || kwp.IsHeldKWP1281Session))
            {
                return;
            }

            if (commInterface != null && commInterface.CurrentProtocol == CommunicationInterface.Protocol.KWP2000)
            {
                lines.Add(string.Empty);
                lines.Add(Me75BenchPin121Note);
            }
        }
    }

}

// vi: set sw=4 ts=8 expandtab:
