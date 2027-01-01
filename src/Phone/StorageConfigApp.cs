// File: src/Phone/StorageConfigApp.cs
// Purpose: Lifecycle and open/close coordination for the injected Storage phone app
// Author: GTx

#nullable enable

using System;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
#if IL2CPP
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.UI.Phone;
using S1Phone = Il2CppScheduleOne.UI.Phone.Phone;
using S1TmpFontAsset = Il2CppTMPro.TMP_FontAsset;
using S1TmpTextComponent = Il2CppTMPro.TextMeshProUGUI;
using S1TmpTextAlignment = Il2CppTMPro.TextAlignmentOptions;
using S1UnityAction = System.Action;
using S1ExitDelegate = Il2CppScheduleOne.GameInput.ExitDelegate;
using S1ExitAction = Il2CppScheduleOne.ExitAction;
#elif MONO
using ScheduleOne;
using ScheduleOne.DevUtilities;
using ScheduleOne.PlayerScripts;
using ScheduleOne.UI.Phone;
using S1Phone = ScheduleOne.UI.Phone.Phone;
using S1TmpFontAsset = TMPro.TMP_FontAsset;
using S1TmpTextComponent = TMPro.TextMeshProUGUI;
using S1TmpTextAlignment = TMPro.TextAlignmentOptions;
using S1UnityAction = UnityEngine.Events.UnityAction;
using S1ExitDelegate = ScheduleOne.GameInput.ExitDelegate;
using S1ExitAction = ScheduleOne.ExitAction;
#endif

namespace S1StorageCustomization.Phone
{
	/// <summary>
	/// The kind of text component the game's phone UI uses for app icon labels. The Storage app panel
	/// builds its content text components to match the kind detected on the cloned icon's label, so
	/// panel text renders with the same component type (and font) the game itself uses.
	/// </summary>
	public enum PhoneLabelTextKind
	{
		/// <summary>Legacy UnityEngine.UI.Text components; the font is a UnityEngine.Font.</summary>
		Legacy,

		/// <summary>TextMeshPro components; the font is a TMP font asset.</summary>
		TextMeshPro,
	}

	/// <summary>
	/// The Storage phone app: builds the content panel under the game's AppsCanvas (top-anchored
	/// chrome plus the scrollable per-item storage editor) and coordinates opening/closing using
	/// only public game APIs. The open/close sequence mirrors the native <c>App&lt;T&gt;.SetOpen</c>
	/// pattern (AppsCanvas/HomeScreen visibility, phone orientation, look offset, <c>S1Phone.ActiveApp</c>
	/// bookkeeping, and the UIScreenManager screen stack).
	/// </summary>
	/// <remarks>
	/// All Unity work happens on the main thread (driven by the injector's MelonCoroutines routine and
	/// game event callbacks). Delegate subscriptions are cached in fields and removed in <see cref="Detach"/>.
	/// </remarks>
	public sealed class StorageConfigApp
	{
		/// <summary>
		/// Name of the app panel GameObject (child of the game AppsCanvas).
		/// </summary>
		private const string PanelObjectName = "S1Storage_AppPanel";

		/// <summary>
		/// Name of the content root GameObject inside the app panel.
		/// </summary>
		private const string ContentObjectName = "S1Storage_AppContent";

		/// <summary>
		/// Name of the solid backdrop GameObject covering the app content area.
		/// </summary>
		private const string BackdropObjectName = "S1Storage_Background";

		/// <summary>
		/// Phone look-offset multiplier while a horizontal app is open (native apps use 0.6).
		/// </summary>
		private const float HorizontalLookOffsetMultiplier = 0.6f;

		/// <summary>
		/// Phone look-offset multiplier when no app is open (native apps use 1).
		/// </summary>
		private const float NeutralLookOffsetMultiplier = 1f;

		/// <summary>
		/// Tracks whether this app is currently open.
		/// </summary>
		private bool _isOpen;

		/// <summary>
		/// The app panel GameObject (child of the AppsCanvas transform).
		/// </summary>
		private GameObject? _panel;

		/// <summary>
		/// The content root inside the panel; toggled with the open state.
		/// </summary>
		private GameObject? _content;

		/// <summary>
		/// The game screen component registered with the UIScreenManager while open.
		/// </summary>
		private UIScreen? _screen;

		/// <summary>
		/// The cloned home-screen icon's selectable, used to restore gamepad focus.
		/// </summary>
		private UISelectable? _iconSelectable;

		/// <summary>
		/// The text component kind detected on the cloned icon's label; drives the component type built
		/// for the panel text.
		/// </summary>
		private PhoneLabelTextKind _labelKind;

		/// <summary>
		/// Legacy font reused from the cloned icon's label, when the label uses legacy Text.
		/// </summary>
		private Font? _legacyFont;

		/// <summary>
		/// TMP font asset reused from the cloned icon's label, when the label uses TextMeshPro.
		/// </summary>
		private S1TmpFontAsset? _tmpFont;

		/// <summary>
		/// The editor UI instance that owns the scrollable content.
		/// </summary>
		private StorageEditorUi? _editorUi;

		/// <summary>
		/// Delegate for phone closeApps event.
		/// </summary>
		private Action? _closeAppsAction;

		/// <summary>
		/// Delegate for phone onPhoneClosed event.
		/// </summary>
		private Action? _phoneClosedAction;

		/// <summary>
		/// Exit key delegate.
		/// </summary>
		private S1ExitDelegate? _exitDelegate;

		/// <summary>
		/// Attaches this app instance to the injected home-screen icon and prepares the app panel.
		/// </summary>
		/// <param name="iconSelectable">The UISelectable on the cloned home-screen icon.</param>
		/// <param name="labelKind">The text component kind detected on the icon's label.</param>
		/// <param name="legacyFont">Legacy font from the icon label (if applicable).</param>
		/// <param name="tmpFont">TMP font asset from the icon label (if applicable).</param>
		public void Attach(UISelectable? iconSelectable, PhoneLabelTextKind labelKind, Font? legacyFont, S1TmpFontAsset? tmpFont)
		{
			_iconSelectable = iconSelectable;
			_labelKind = labelKind;
			_legacyFont = legacyFont;
			_tmpFont = tmpFont;

			// Build the app panel under the AppsCanvas
			if (!PlayerSingleton<AppsCanvas>.InstanceExists)
			{
				MelonLogger.Error("S1StorageCustomization: AppsCanvas not available when attaching Storage app.");
				return;
			}

			Transform appsCanvasTransform = PlayerSingleton<AppsCanvas>.Instance.transform;

			// Create or reuse the panel
			_panel = appsCanvasTransform.Find(PanelObjectName)?.gameObject;
			if (_panel == null)
			{
				_panel = new GameObject(PanelObjectName);
				_panel.layer = appsCanvasTransform.gameObject.layer;
				_panel.transform.SetParent(appsCanvasTransform, false);
				// The panel stays active (native App<T> pattern): the game's AppsCanvas canvas
				// component gates rendering — it is disabled while the phone shows the home screen —
				// so an active panel is invisible until the app opens. Only the content toggles.

				// Panel RectTransform: full-screen under AppsCanvas
				var panelRect = _panel.AddComponent<RectTransform>();
				panelRect.anchorMin = Vector2.zero;
				panelRect.anchorMax = Vector2.one;
				panelRect.offsetMin = Vector2.zero;
				panelRect.offsetMax = Vector2.zero;

				// Content root
				_content = new GameObject(ContentObjectName);
				_content.layer = _panel.layer;
				_content.transform.SetParent(_panel.transform, false);
				var contentRect = _content.AddComponent<RectTransform>();
				contentRect.anchorMin = Vector2.zero;
				contentRect.anchorMax = Vector2.one;
				contentRect.offsetMin = new Vector2(20f, 20f);
				contentRect.offsetMax = new Vector2(-20f, -20f);

				// Solid, non-interactive backdrop: hides the game world while the app is open. It must
				// live under _content (so it hides with the app) and must NOT be a raycast target:
				// an always-active full-screen raycast blocker parented to the permanently-active panel
				// would occlude sibling mod app panels (e.g. S1StackCustomization) that load earlier
				// and therefore render underneath this one.
				var backdrop = new GameObject(BackdropObjectName);
				backdrop.layer = _content.layer;
				backdrop.transform.SetParent(_content.transform, false);
				var backdropRect = backdrop.AddComponent<RectTransform>();
				backdropRect.anchorMin = Vector2.zero;
				backdropRect.anchorMax = Vector2.one;
				backdropRect.offsetMin = Vector2.zero;
				backdropRect.offsetMax = Vector2.zero;
				var backdropImage = backdrop.AddComponent<Image>();
				backdropImage.color = new Color(0f, 0f, 0f, 0.95f);
				backdropImage.raycastTarget = false;

				// Build the editor UI
				_editorUi = new StorageEditorUi();
				_editorUi.Build(_content.transform, _labelKind, _legacyFont, _tmpFont);

				// Register as a UIScreen
				_screen = _panel.AddComponent<UIScreen>();
				// Priority is handled by UIScreenManager automatically
			}
			else
			{
				// Panel exists from a previous injection cycle; reuse it
				_content = _panel.transform.Find(ContentObjectName)?.gameObject;
				if (_content != null)
				{
					_editorUi = new StorageEditorUi();
					_editorUi.Build(_content.transform, _labelKind, _legacyFont, _tmpFont);
				}
				_screen = _panel.GetComponent<UIScreen>();
			}

			// Subscribe to phone events
			SubscribeToPhoneEvents();

			// Initial state: closed. The panel stays active (the AppsCanvas canvas gates rendering);
			// only the content toggles with the open state.
			if (_content != null)
				_content.SetActive(false);
		}

		/// <summary>
		/// Toggles the app open/closed, mirroring native app behaviour.
		/// </summary>
		public void ToggleOpen()
		{
			SetOpen(!_isOpen);
		}

		/// <summary>
		/// Opens or closes the app panel, mirroring the native App&lt;T&gt;.SetOpen coordination.
		/// </summary>
		public void SetOpen(bool open)
		{
			try
			{
				if (open && _panel == null)
				{
					MelonLogger.Error("S1StorageCustomization: cannot open the Storage app; the app panel is missing.");
					return;
				}

				if (open && PlayerSingleton<S1Phone>.InstanceExists)
				{
					// Mirror the native App<T>.SetOpen warning when another app is already active.
					GameObject? activeApp = S1Phone.ActiveApp;
					if (activeApp != null && _panel != null && activeApp != _panel)
					{
						MelonLogger.Warning(
							$"S1StorageCustomization: phone app '{activeApp.name}' is already open; opening Storage on top of it.");
					}
				}

				_isOpen = open;

				// Native App<T>.SetOpen coordination through public APIs only.
				if (PlayerSingleton<AppsCanvas>.InstanceExists)
				{
					PlayerSingleton<AppsCanvas>.Instance.SetIsOpen(open);
				}

				if (PlayerSingleton<HomeScreen>.InstanceExists)
				{
					PlayerSingleton<HomeScreen>.Instance.SetIsOpen(!open);
				}

				if (open)
				{
					if (PlayerSingleton<S1Phone>.InstanceExists)
					{
						S1Phone.Instance.SetIsHorizontal(true);
						S1Phone.Instance.SetLookOffsetMultiplier(HorizontalLookOffsetMultiplier);
					}

					if (_panel != null)
					{
						S1Phone.ActiveApp = _panel;
					}

					if (_iconSelectable != null && PlayerSingleton<HomeScreen>.InstanceExists)
					{
						PlayerSingleton<HomeScreen>.Instance.LastSelectedSelectable = _iconSelectable;
					}

					if (_screen != null && Singleton<UIScreenManager>.InstanceExists)
					{
						Singleton<UIScreenManager>.Instance.AddScreen(_screen);
					}

					if (_content != null)
					{
						_content.SetActive(true);
					}

					// Enable gamepad navigation for the editor rows now that they are active
					if (_editorUi != null)
					{
						_editorUi.AttachToScreen(_screen);
					}
				}
				else
				{
					if (_panel != null && S1Phone.ActiveApp == _panel)
					{
						S1Phone.ActiveApp = null;
					}

					if (_screen != null && Singleton<UIScreenManager>.InstanceExists)
						{
							Singleton<UIScreenManager>.Instance.RemoveScreen(_screen);
					}

					if (PlayerSingleton<S1Phone>.InstanceExists)
					{
						S1Phone.Instance.SetIsHorizontal(false);
						S1Phone.Instance.SetLookOffsetMultiplier(NeutralLookOffsetMultiplier);
					}

					if (Singleton<CursorManager>.InstanceExists)
					{
						Singleton<CursorManager>.Instance.SetCursorAppearance(CursorManager.ECursorType.Default);
					}

					if (_content != null)
					{
						_content.SetActive(false);
					}
				}
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"S1StorageCustomization: error {(open ? "opening" : "closing")} the Storage app: {ex}");
			}
		}

		/// <summary>
		/// Detaches this app instance (called when "Main" scene unloads).
		/// </summary>
		public void Detach()
		{
			try
			{
				if (_isOpen)
					SetOpen(false);

				// Unsubscribe from phone events
				if (_exitDelegate != null)
				{
					GameInput.DeregisterExitListener(_exitDelegate);
					_exitDelegate = null;
				}

				if (PlayerSingleton<S1Phone>.InstanceExists)
				{
					S1Phone phone = PlayerSingleton<S1Phone>.Instance;
					if (_closeAppsAction != null)
					{
						phone.closeApps -= _closeAppsAction;
						_closeAppsAction = null;
					}

					if (_phoneClosedAction != null)
					{
						phone.onPhoneClosed -= _phoneClosedAction;
						_phoneClosedAction = null;
					}

					if (_panel != null && S1Phone.ActiveApp == _panel)
					{
						S1Phone.ActiveApp = null;
					}
				}

				if (_editorUi != null)
				{
					_editorUi.Destroy();
					_editorUi = null;
				}

				if (_panel != null)
				{
					Object.Destroy(_panel);
					_panel = null;
				}

				_content = null;
				_screen = null;
				_iconSelectable = null;
				_legacyFont = null;
				_tmpFont = null;
				_isOpen = false;

				MelonLogger.Msg("S1StorageCustomization: Storage app detached.");
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"S1StorageCustomization: error detaching Storage app: {ex}");
			}
		}

		/// <summary>
		/// Subscribes to the phone close events and registers the exit-key listener, mirroring the
		/// native App&lt;T&gt;.Start wiring.
		/// </summary>
		private void SubscribeToPhoneEvents()
		{
			try
			{
				if (!PlayerSingleton<S1Phone>.InstanceExists)
				{
					MelonLogger.Error("S1StorageCustomization: Phone instance missing; cannot subscribe to phone events.");
					return;
				}

				S1Phone phone = PlayerSingleton<S1Phone>.Instance;

				_closeAppsAction = HandleCloseApps;
				phone.closeApps += _closeAppsAction;

				_phoneClosedAction = HandlePhoneClosed;
				phone.onPhoneClosed += _phoneClosedAction;

				CreateExitDelegate();
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"S1StorageCustomization: error subscribing to phone events: {ex}");
			}
		}

		/// <summary>
		/// Creates the IL2CPP-safe / Mono-native exit delegate instance.
		/// </summary>
		private void CreateExitDelegate()
		{
#if IL2CPP
			// IL2CPP: convert the managed handler to the generated game delegate type.
			_exitDelegate = Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<S1ExitDelegate>(
				new System.Action<S1ExitAction>(HandleExitKey));
#else
			_exitDelegate = new S1ExitDelegate(HandleExitKey);
#endif
			GameInput.RegisterExitListener(_exitDelegate, 1);
		}

		/// <summary>
		/// Closes the app when the exit key is pressed while it is open (mirrors App&lt;T&gt;.Exit).
		/// </summary>
		/// <param name="exitAction">The game's exit action.</param>
		private void HandleExitKey(S1ExitAction exitAction)
		{
			try
			{
				if (exitAction.Used || !_isOpen)
				{
					return;
				}

				if (!PlayerSingleton<S1Phone>.InstanceExists)
				{
					return;
				}

				S1Phone phone = PlayerSingleton<S1Phone>.Instance;
				if (!phone.IsOpen || !phone.State.IsAcceptingInput)
				{
					return;
				}

				exitAction.Used = true;
				SetOpen(false);
			}
			catch (Exception ex)
			{
				MelonLogger.Error($"S1StorageCustomization: error in exit-key handler: {ex}");
			}
		}

		/// <summary>
		/// Handles the phone's closeApps event (closes all apps).
		/// </summary>
		private void HandleCloseApps()
		{
			if (_isOpen)
			{
				SetOpen(false);
			}
		}

		/// <summary>
		/// Handles the phone's onPhoneClosed event.
		/// </summary>
		private void HandlePhoneClosed()
		{
			if (_isOpen)
			{
				SetOpen(false);
			}
		}

		/// <summary>
		/// Gets whether the app is currently open.
		/// </summary>
		public bool IsOpen => _isOpen;
	}
}