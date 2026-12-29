import { useEffect, useState } from 'react'
import './App.css'
import { ProximityEndPoint } from '@signalr-proximity/client'
import type { ConnectionState, ProximityConnection, ProximityNotifier, Sender } from '@signalr-proximity/client'
import { schoolContract } from './contracts.ISchoolContract'
import type { ISchoolContract } from './contracts.ISchoolContract'
import { toastNotificationsContract } from './contracts.IToastNotificationsContract'
import type { IToastNotificationsContract, ToasterRequest } from './contracts.IToastNotificationsContract'

// --- Data ---
const ALL_USERS = [
  "Professor", "Berlin", "Denver", "Helsinki", "Moscou", "Nairobi", "Oslo", "Rio", "Tokio"
];

const ALL_GROUPS = ["group1", "group2"];

const CURRENT_USER = "Professor";

// --- Interfaces for Log ---
interface LogEntry {
  time: string;
  message: string;
  type: 'school' | 'toast' | 'info';
}

function App() {
  const [schoolState, setSchoolState] = useState<ConnectionState>("Disconnected");
  const [toastState, setToastState] = useState<ConnectionState>("Disconnected");
  const [schoolConnection, setSchoolConnection] = useState<ProximityConnection<ISchoolContract> | null>(null);

  // UI State
  const [message, setMessage] = useState("Hello from React");
  const [logs, setLogs] = useState<LogEntry[]>([]);
  const [selectedUsers, setSelectedUsers] = useState<string[]>([]);
  const [selectedGroups, setSelectedGroups] = useState<string[]>([]);

  const addLog = (msg: string, type: 'school' | 'toast' | 'info') => {
    setLogs(prev => [{ time: new Date().toLocaleTimeString(), message: msg, type }, ...prev]);
  };

  // --- Handlers (defined inside component to access addLog) ---
  class SchoolHandler implements ISchoolContract {
    Send(message: string, from: string): void {
      console.log("SCHOOL MSG", message, from);
      addLog(`[SCHOOL] From ${from}: ${message}`, 'school');
    }

    OnWorkflowProgess(progress: import('./contracts.ISchoolContract').WorkflowProgess): void {
      console.log("SCHOOL PROGRESS", progress);

      addLog(`[PROGRESS] ${JSON.stringify(progress)}`, 'school');
    }
  }

  class ToastNotificationsHandler implements IToastNotificationsContract {
    ShowInformation(request: ToasterRequest): void { addLog(`[INFO] ${request.title}: ${request.message}`, 'toast'); }
    ShowSuccess(request: ToasterRequest): void { addLog(`[SUCCESS] ${request.title}: ${request.message}`, 'toast'); }
    ShowWarning(request: ToasterRequest): void { addLog(`[WARNING] ${request.title}: ${request.message}`, 'toast'); }
    ShowError(request: ToasterRequest): void { addLog(`[ERROR] ${request.title}: ${request.message}`, 'toast'); }
  }

  const baseUrl = "https://localhost:5011";

  useEffect(() => {
    const endPoint = new ProximityEndPoint(baseUrl)
      .withUserName(CURRENT_USER)
      .keepConnected()
      .withLogger(error => addLog(error.message, 'info'));
    const schoolCnx = endPoint.connect(schoolContract);
    const toastCnx = endPoint.connect(toastNotificationsContract);

    schoolCnx.client.attach(new SchoolHandler());
    toastCnx.client.attach(new ToastNotificationsHandler());
    const ends = [schoolCnx.onStateChanged(setSchoolState), toastCnx.onStateChanged(setToastState)];
    schoolCnx.onConnected(() => setSchoolConnection(schoolCnx));

    // Leaving the page before the end of a start is not a failure.
    let left = false;
    for (const cnx of [schoolCnx, toastCnx])
      cnx.start().catch(error => { if (!left) addLog(`Connection failed: ${error}`, 'info'); });

    return () => {
      left = true;
      ends.forEach(end => end());
      schoolCnx.stop();
      toastCnx.stop();
    };
  }, []);

  // --- Actions ---
  const send = async (target: (notifier: ProximityNotifier<ISchoolContract>) => Sender<ISchoolContract>, suffixDesc: string) => {
    if (!schoolConnection) return;
    try {
      await target(schoolConnection.notifier).Send(`${message} (${suffixDesc})`, CURRENT_USER);
      addLog(`Sent to ${suffixDesc}`, 'info');
    } catch (e) {
      console.error("Send failed", e);
      addLog(`Send failed: ${e}`, 'info');
    }
  };

  const sendToAll = () => send(n => n.toAll(), "All");
  const sendToOthers = () => send(n => n.toOthers(), "Others");

  const sendToUsers = () => {
    if (selectedUsers.length === 0) return alert("Select at least one user");
    send(n => n.toUsers(...selectedUsers), `Users [${selectedUsers.join(', ')}]`);
  };

  const sendToGroups = () => {
    if (selectedGroups.length === 0) return alert("Select at least one group");
    send(n => n.toGroups(...selectedGroups), `Groups [${selectedGroups.join(', ')}]`);
  };

  const changeGroups = async (join: boolean) => {
    if (!schoolConnection) return;
    try {
      await (join ? schoolConnection.client.joinGroups(...selectedGroups) : schoolConnection.client.quitGroups(...selectedGroups));
      addLog(`${join ? "Joined" : "Quitted"} [${selectedGroups.join(', ')}]`, 'info');
    } catch (e) {
      addLog(`Groups failed: ${e}`, 'info');
    }
  };

  // --- Toggles ---
  const toggleUser = (user: string) => {
    setSelectedUsers(prev => prev.includes(user) ? prev.filter(u => u !== user) : [...prev, user]);
  };
  const toggleGroup = (group: string) => {
    setSelectedGroups(prev => prev.includes(group) ? prev.filter(g => g !== group) : [...prev, group]);
  };

  return (
    <div className="App" style={{ display: 'flex', gap: '20px', padding: '20px', textAlign: 'left', minHeight: '100vh', boxSizing: 'border-box' }}>
      <div style={{ flex: 1, display: 'flex', flexDirection: 'column', gap: '20px' }}>
        <h1>Proximity React Client ({CURRENT_USER})</h1>

        <div className="card">
          <h3>Message</h3>
          <input
            type="text"
            value={message}
            onChange={(e) => setMessage(e.target.value)}
            style={{ width: '100%', padding: '8px', boxSizing: 'border-box' }}
          />
        </div>

        <div className="card" style={{ display: 'flex', gap: '10px' }}>
          <button onClick={sendToAll} disabled={schoolState !== "Connected"}>Send To All</button>
          <button onClick={sendToOthers} disabled={schoolState !== "Connected"}>Send To Others</button>
        </div>

        <div className="card">
          <h3>Target Users</h3>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: '10px' }}>
            {ALL_USERS.map(u => (
              <label key={u} style={{ cursor: 'pointer', display: 'flex', alignItems: 'center', gap: '5px' }}>
                <input
                  type="checkbox"
                  checked={selectedUsers.includes(u)}
                  onChange={() => toggleUser(u)}
                /> {u}
              </label>
            ))}
          </div>
          <button onClick={sendToUsers} disabled={schoolState !== "Connected" || selectedUsers.length === 0} style={{ marginTop: '10px' }}>
            Send to Selected Users
          </button>
        </div>

        <div className="card">
          <h3>Target Groups</h3>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: '10px' }}>
            {ALL_GROUPS.map(g => (
              <label key={g} style={{ cursor: 'pointer', display: 'flex', alignItems: 'center', gap: '5px' }}>
                <input
                  type="checkbox"
                  checked={selectedGroups.includes(g)}
                  onChange={() => toggleGroup(g)}
                /> {g}
              </label>
            ))}
          </div>
          <button onClick={sendToGroups} disabled={schoolState !== "Connected" || selectedGroups.length === 0} style={{ marginTop: '10px' }}>
            Send to Selected Groups
          </button>
          <button onClick={() => changeGroups(true)} disabled={schoolState !== "Connected" || selectedGroups.length === 0}>Join</button>
          <button onClick={() => changeGroups(false)} disabled={schoolState !== "Connected" || selectedGroups.length === 0}>Quit</button>
        </div>

        <div className="card">
          <p>Status School: {schoolState === "Connected" ? "✅" : "❌"} {schoolState}</p>
          <p>Status Toast: {toastState === "Connected" ? "✅" : "❌"} {toastState}</p>
        </div>
      </div>

      <div style={{ flex: 1, borderLeft: '1px solid #ccc', paddingLeft: '20px', display: 'flex', flexDirection: 'column' }}>
        <h3>Logs</h3>
        <div style={{
          flex: 1,
          overflowY: 'auto',
          background: '#f0f0f0',
          padding: '10px',
          borderRadius: '4px',
          fontFamily: 'monospace',
          fontSize: '0.9em',
          maxHeight: '90vh'
        }}>
          {logs.map((l, i) => (
            <div key={i} style={{ marginBottom: '4px', color: l.type === 'school' ? 'blue' : l.type === 'toast' ? 'green' : 'gray' }}>
              [{l.time}] {l.message}
            </div>
          ))}
        </div>
      </div>
    </div>
  )
}

export default App
