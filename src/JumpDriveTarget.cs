using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace MinimapGpsHide
{
    /// <summary>
    /// v1.8: sets the Jump Drive target selected in the MiniMap fork's INBOX (Alt+RMB) to the
    /// work GPS with adjusted coordinates created/found by the mod.
    ///
    /// Protocol (mod message channels):
    ///   85624360125 mod -> plugin: "JDTARGET|seq|hash|nameBase64|x|y|z|driveId1,driveId2,..."
    ///   85624360126 plugin -> mod: "JDOK|seq|count" / "JDERR|seq|reason" / "JDWAIT|seq|count"
    ///
    /// SE 1.211.19 has no public IMyJumpDrive.SetJumpTarget: the terminal selects a GPS by
    /// setting private MyJumpDrive.m_selectedGps and calling private SelectTarget(), which sets
    /// m_targetSync.Value = gps.Hash and m_selectedBeaconId.Value = 0 (BothWays Sync fields
    /// replicated via MyPropertySyncStateGroup; on the client this is the same path used by the
    /// terminal Select button). We mirror that via reflection, verify the properties, and never
    /// call Jump()/SetAutoPilotEnabled(). If the mod just created the GPS, it may not be in the
    /// player's GPS collection yet; the request is kept pending and retried until it appears.
    /// </summary>
    internal static class JumpDriveTarget
    {
        public const long RequestChannel = 85624360125L;
        public const long ResponseChannel = 85624360126L;

        private static readonly Action<object> RequestHandler = OnRequest;
        private static bool _subscribed;
        private static bool _hasPending;
        private static string _pendingPayload;
        private static int _pendingSeq;
        private static int _pendingStartMs;
        private static int _lastRetryMs;
        private static object _pendingSession;
        // The mod waits 600 game ticks (~10 s at 60 Hz) for a plugin reply; time out a bit
        // earlier (5 s) so the JDERR reaches the mod before its own request timeout.
        private const int PendingTimeoutMs = 5000;
        private const int RetryIntervalMs = 100;

        private static Type _jumpDriveType;
        private static FieldInfo _selectedGpsField;
        private static FieldInfo _targetSyncField;
        private static FieldInfo _selectedBeaconIdField;
        private static FieldInfo _jumpTargetField;
        private static MethodInfo _selectTargetMethod;
        private static bool _reflectionValidated;
        private static string _reflectionValidationError;
        private static bool _reflectionWarned;

        public static bool Subscribe()
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities == null)
                    return false;
                utilities.RegisterMessageHandler(RequestChannel, RequestHandler);
                _subscribed = true;
                MinimapVisibility.Log("Subscribed to MiniMap Jump Drive target channel " + RequestChannel);
                return true;
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: failed to subscribe to Jump Drive channel " + RequestChannel + ": " + e.Message);
                return false;
            }
        }

        public static void Unsubscribe()
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities != null && _subscribed)
                    utilities.UnregisterMessageHandler(RequestChannel, RequestHandler);
            }
            catch
            {
            }
            _subscribed = false;
            ClearPending();
        }

        private static bool IsPendingSessionValid()
        {
            object session = MySession.Static;
            return session != null && ReferenceEquals(session, _pendingSession);
        }

        public static void Tick()
        {
            if (!_hasPending)
                return;
            try
            {
                if (!IsPendingSessionValid())
                {
                    MinimapVisibility.Log("Jump Drive target pending cancelled: session changed");
                    ClearPending();
                    return;
                }
                int now = Environment.TickCount;
                if (unchecked(now - _pendingStartMs) >= PendingTimeoutMs)
                {
                    string timeoutSeq = _pendingSeq.ToString(CultureInfo.InvariantCulture);
                    MinimapVisibility.Log("Jump Drive target pending timeout seq=" + timeoutSeq + " (GPS not found in player list)");
                    ClearPending();
                    SendResponse("JDERR|" + timeoutSeq + "|gps not found");
                    return;
                }
                if (unchecked(now - _lastRetryMs) < RetryIntervalMs)
                    return;
                _lastRetryMs = now;
                ProcessPayload(_pendingPayload, true);
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: JumpDriveTarget.Tick: " + e.Message);
                if (_hasPending)
                {
                    string seqText = _pendingSeq.ToString(CultureInfo.InvariantCulture);
                    ClearPending();
                    SendResponse("JDERR|" + seqText + "|internal error");
                }
            }
        }

        private static void OnRequest(object payload)
        {
            string text = payload as string;
            try
            {
                if (string.IsNullOrEmpty(text))
                    return;
                ProcessPayload(text, false);
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: JumpDriveTarget.OnRequest: " + e.Message);
                if (!string.IsNullOrEmpty(text))
                {
                    ClearPending();
                    SendResponse("JDERR|" + ExtractSeqOrZero(text).ToString(CultureInfo.InvariantCulture) + "|internal error");
                }
            }
        }

        private static void ProcessPayload(string text, bool retry)
        {
            // A new request unconditionally cancels any older pending request before processing.
            if (!retry)
                ClearPending();
            else if (!IsPendingSessionValid())
            {
                ClearPending();
                return;
            }

            int seq, hash;
            string name, error;
            Vector3D coords;
            long[] driveIds;
            if (!TryParseRequest(text, out seq, out hash, out name, out coords, out driveIds, out error))
            {
                if (!retry)
                {
                    MinimapVisibility.Log("WARN: Jump Drive request parse failed: " + error);
                    int errorSeq = ExtractSeqOrZero(text);
                    SendResponse("JDERR|" + errorSeq.ToString(CultureInfo.InvariantCulture) + "|" + error);
                }
                return;
            }

            IMyGps gps = FindPlayerGps(hash, name, coords);
            if (gps == null)
            {
                if (!retry)
                {
                    _hasPending = true;
                    _pendingPayload = text;
                    _pendingSeq = seq;
                    _pendingSession = MySession.Static;
                    _pendingStartMs = Environment.TickCount;
                    _lastRetryMs = Environment.TickCount;
                    MinimapVisibility.Log("Jump Drive target seq=" + seq.ToString(CultureInfo.InvariantCulture) + " pending: GPS hash=" + hash.ToString(CultureInfo.InvariantCulture) + " not in player list yet");
                    SendResponse("JDWAIT|" + seq.ToString(CultureInfo.InvariantCulture) + "|" + driveIds.Length.ToString(CultureInfo.InvariantCulture));
                }
                return;
            }

            if (retry && !IsPendingSessionValid())
            {
                ClearPending();
                return;
            }

            int applied;
            string applyError;
            if (!ApplyTargetToDrives(gps, driveIds, out applied, out applyError))
            {
                ClearPending();
                MinimapVisibility.Log("Jump Drive target seq=" + seq.ToString(CultureInfo.InvariantCulture) + " failed: " + applyError);
                SendResponse("JDERR|" + seq.ToString(CultureInfo.InvariantCulture) + "|" + applyError);
                return;
            }
            ClearPending();
            MinimapVisibility.Log("Jump Drive target seq=" + seq.ToString(CultureInfo.InvariantCulture) + " applied to " + applied.ToString(CultureInfo.InvariantCulture) + " drive(s): GPS '" + (gps.Name ?? "") + "' hash=" + gps.Hash.ToString(CultureInfo.InvariantCulture));
            SendResponse("JDOK|" + seq.ToString(CultureInfo.InvariantCulture) + "|" + applied.ToString(CultureInfo.InvariantCulture));
        }

        private static void ClearPending()
        {
            _hasPending = false;
            _pendingPayload = null;
            _pendingSeq = 0;
            _pendingSession = null;
        }

        private static void SendResponse(string payload)
        {
            try
            {
                MyAPIUtilities utilities = MyAPIUtilities.Static;
                if (utilities != null)
                    utilities.SendModMessage(ResponseChannel, (object)payload);
            }
            catch (Exception e)
            {
                MinimapVisibility.Log("WARN: Jump Drive response failed: " + e.Message);
            }
        }

        /// <summary>Best-effort seq extraction for malformed JDTARGET payloads (falls back to 0).</summary>
        internal static int ExtractSeqOrZero(string payload)
        {
            try
            {
                if (string.IsNullOrEmpty(payload))
                    return 0;
                string[] p = payload.Split('|');
                int seq;
                if (p.Length >= 2 && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq))
                    return seq;
            }
            catch
            {
            }
            return 0;
        }

        internal static bool TryParseRequest(string payload, out int seq, out int hash, out string name,
            out Vector3D coords, out long[] driveIds, out string error)
        {
            seq = 0;
            hash = 0;
            name = "";
            coords = Vector3D.Zero;
            driveIds = new long[0];
            error = "";
            if (string.IsNullOrEmpty(payload))
            {
                error = "empty payload";
                return false;
            }
            string[] p = payload.Split('|');
            if (p.Length != 8 || p[0] != "JDTARGET")
            {
                error = "bad format";
                return false;
            }
            if (!int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq)
                || !int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out hash))
            {
                error = "bad seq/hash";
                return false;
            }
            try
            {
                name = Encoding.UTF8.GetString(Convert.FromBase64String(p[3] ?? ""));
            }
            catch
            {
                name = "";
            }
            double x, y, z;
            if (!double.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                || !double.TryParse(p[5], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                || !double.TryParse(p[6], NumberStyles.Float, CultureInfo.InvariantCulture, out z))
            {
                error = "bad coords";
                return false;
            }
            coords = new Vector3D(x, y, z);
            string[] idParts = (p[7] ?? "").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            List<long> ids = new List<long>(idParts.Length);
            for (int i = 0; i < idParts.Length; i++)
            {
                long id;
                if (long.TryParse(idParts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id != 0)
                    ids.Add(id);
            }
            if (ids.Count == 0)
            {
                error = "no drive ids";
                return false;
            }
            driveIds = ids.ToArray();
            return true;
        }

        internal static string BuildResponse(bool ok, bool wait, int seq, string value)
        {
            return (wait ? "JDWAIT|" : ok ? "JDOK|" : "JDERR|")
                + seq.ToString(CultureInfo.InvariantCulture) + "|" + (value ?? "");
        }

        private static IMyGps FindPlayerGps(int hash, string name, Vector3D coords)
        {
            try
            {
                var session = MyAPIGateway.Session;
                var player = session != null ? session.Player : null;
                if (session == null || player == null || session.GPS == null)
                    return null;
                List<IMyGps> list = new List<IMyGps>(64);
                session.GPS.GetGpsList(player.IdentityId, list);
                IMyGps byName = null;
                for (int i = 0; i < list.Count; i++)
                {
                    IMyGps g = list[i];
                    if (g == null)
                        continue;
                    if (g.Hash == hash)
                        return g;
                    if (byName == null && !string.IsNullOrEmpty(name) && string.Equals(g.Name, name, StringComparison.Ordinal)
                        && Vector3D.DistanceSquared(g.Coords, coords) <= 1.0)
                        byName = g;
                }
                return byName;
            }
            catch
            {
                return null;
            }
        }

        private static void EnsureReflection()
        {
            if (_jumpDriveType != null)
                return;
            _jumpDriveType = AccessTools.TypeByName("Sandbox.Game.Entities.MyJumpDrive");
            if (_jumpDriveType == null)
            {
                _reflectionValidated = false;
                _reflectionValidationError = "MyJumpDrive type not found";
                WarnReflectionOnce(_reflectionValidationError);
                return;
            }
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            _selectedGpsField = _jumpDriveType.GetField("m_selectedGps", flags);
            _targetSyncField = _jumpDriveType.GetField("m_targetSync", flags);
            _selectedBeaconIdField = _jumpDriveType.GetField("m_selectedBeaconId", flags);
            _jumpTargetField = _jumpDriveType.GetField("m_jumpTarget", flags);
            _selectTargetMethod = _jumpDriveType.GetMethod("SelectTarget", flags, null, Type.EmptyTypes, null);
            _reflectionValidationError = ValidateReflectionTargets();
            _reflectionValidated = _reflectionValidationError == null;
            if (!_reflectionValidated)
                WarnReflectionOnce(_reflectionValidationError);
        }

        private static void WarnReflectionOnce(string reason)
        {
            if (_reflectionWarned)
                return;
            _reflectionWarned = true;
            MinimapVisibility.Log("WARN: Jump Drive target reflection validation failed: " + reason);
        }

        internal static string ValidateReflectionTargets()
        {
            if (_jumpDriveType == null)
                return "MyJumpDrive type not found";
            List<string> missing = new List<string>();
            if (_selectedGpsField == null)
                missing.Add("m_selectedGps");
            if (_targetSyncField == null)
                missing.Add("m_targetSync");
            if (_selectedBeaconIdField == null)
                missing.Add("m_selectedBeaconId");
            if (_selectTargetMethod == null)
                missing.Add("SelectTarget()");
            if (missing.Count > 0)
                return "jump drive reflection targets missing: " + string.Join(", ", missing.ToArray());
            if (!typeof(IMyGps).IsAssignableFrom(_selectedGpsField.FieldType))
                return "m_selectedGps has unexpected type " + _selectedGpsField.FieldType.FullName;
            if (_jumpTargetField != null && !typeof(IMyGps).IsAssignableFrom(_jumpTargetField.FieldType))
                return "m_jumpTarget has unexpected type " + _jumpTargetField.FieldType.FullName;
            if (!HasPublicValueProperty(_targetSyncField.FieldType))
                return "m_targetSync type " + _targetSyncField.FieldType.FullName + " has no public Value property";
            if (!HasPublicValueProperty(_selectedBeaconIdField.FieldType))
                return "m_selectedBeaconId type " + _selectedBeaconIdField.FieldType.FullName + " has no public Value property";
            return null;
        }

        private static bool HasPublicValueProperty(Type type)
        {
            if (type == null)
                return false;
            PropertyInfo prop = type.GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
            return prop != null && prop.CanRead && prop.CanWrite && prop.GetIndexParameters().Length == 0;
        }

        private static bool ApplyTargetToDrives(IMyGps gps, long[] driveIds, out int applied, out string error)
        {
            applied = 0;
            error = "";
            EnsureReflection();
            if (!_reflectionValidated)
            {
                error = "jump drive reflection error: "
                    + (_reflectionValidationError ?? "reflection targets unavailable");
                return false;
            }
            for (int i = 0; i < driveIds.Length; i++)
            {
                long id = driveIds[i];
                object driveObj = null;
                try
                {
                    Sandbox.Game.Entities.MyJumpDrive drive;
                    if (!Sandbox.Game.Entities.MyEntities.TryGetEntityById<Sandbox.Game.Entities.MyJumpDrive>(id, out drive, false) || drive == null)
                        continue;
                    Sandbox.ModAPI.IMyJumpDrive api = drive as Sandbox.ModAPI.IMyJumpDrive;
                    if (api == null || !api.IsWorking || !api.HasLocalPlayerAccess())
                        continue;
                    driveObj = drive;
                    _selectedGpsField.SetValue(drive, gps);
                    // SelectTarget() is the same private method used by the terminal Select button:
                    // it sets m_targetSync.Value = m_selectedGps.Hash and m_selectedBeaconId.Value = 0.
                    _selectTargetMethod.Invoke(drive, null);
                    object sync = _targetSyncField.GetValue(drive);
                    bool targetOk = false;
                    if (sync != null)
                    {
                        PropertyInfo valProp = sync.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
                        if (valProp != null)
                        {
                            object v = valProp.GetValue(sync, null);
                            if (v is int && (int)v == gps.Hash)
                                targetOk = true;
                            else
                                valProp.SetValue(sync, gps.Hash, null);
                        }
                    }
                    object beaconSync = _selectedBeaconIdField.GetValue(drive);
                    if (beaconSync != null)
                    {
                        PropertyInfo beaconProp = beaconSync.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
                        if (beaconProp != null)
                            beaconProp.SetValue(beaconSync, 0L, null);
                    }
                    if (_jumpTargetField != null)
                        _jumpTargetField.SetValue(drive, gps);
                    applied++;
                    if (!targetOk)
                        MinimapVisibility.Log("Jump Drive id=" + id.ToString(CultureInfo.InvariantCulture) + " target set via fallback sync value");
                }
                catch (Exception e)
                {
                    MinimapVisibility.Log("WARN: Jump Drive id=" + id.ToString(CultureInfo.InvariantCulture) + " target set failed: " + e.Message);
                }
            }
            if (applied == 0)
            {
                error = "no accessible working jump drive";
                return false;
            }
            return true;
        }
    }
}
