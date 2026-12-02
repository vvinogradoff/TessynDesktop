import { useState } from 'react';
import { useApp } from '../state/AppContext';
import { codexStatusLines, DESKTOP_ONLY_NOTE, effectiveChoice, effortOptions, hasStreaming, modelGroups, modelTitle, profilesFor } from '../lib/engines';
import { ActionButton } from './ActionButton';
import { ConfirmDialog } from './Dialogs';
import { ProfileSwitchDialog } from './ProfileSwitchDialog';
import { useDelivery } from '../api/delivery';
import { rpc } from '../api/rpc';
import { actionKeys, isBusy } from '../lib/delivery';
import type { TreeWorkersResult } from '../api/types';
import { canSwitchTo, summarizeSwitch } from '../lib/profileSwitch';

export function SettingsSheet({ onClose }: { onClose: () => void }) {
	const { state, actions } = useApp();
	const open = state.session!;
	const d = open.detail!;
	const settings = open.settings;
	const catalog = state.catalog;
	const locked = d.state.streamingAlive;
	const [confirmStop, setConfirmStop] = useState(false);
	const [switchAsk, setSwitchAsk] = useState<{ workerCount: number } | null>(null);
	const [switching, setSwitching] = useState(false);
	const favoriteBusy = isBusy(useDelivery(actionKeys.favorite(d.id)));
	const streamingBusy = isBusy(useDelivery(actionKeys.streaming(d.id)));
	const [switchNote, setSwitchNote] = useState<{ text: string; problem: boolean } | null>(null);

	// FR.33: the pickers follow the model's engine; the stored choice is kept, so it returns when the model changes back.
	const choice = effectiveChoice(catalog, settings ?? { modelId: 'default', effort: 'default', profileId: 'default' }, d.state.engine);
	const { defaults, groups } = modelGroups(catalog);
	const efforts = effortOptions(catalog, choice.modelId);
	const profiles = profilesFor(catalog, choice.engine);
	const codex = codexStatusLines(state.codex);

	// ISSUE.013: the picked profile is moved to now (the pick itself is only sent with the next turn).
	const picked = choice.profileId;
	const pickedName = profiles.find((p) => p.id === picked)?.displayName ?? picked ?? '';
	const canSwitch = canSwitchTo(d, picked) && !switching;

	const onSwitchClick = async () => {
		setSwitchNote(null);
		let workerCount = 0;
		try { workerCount = (await rpc<TreeWorkersResult>('tree.workers', { supervisorId: d.id })).workers.length; }
		catch { workerCount = 0; } // the move itself reports a real problem; the question just does not offer the workers
		setSwitchAsk({ workerCount });
	};

	const onSwitch = async (includeDescendants: boolean) => {
		setSwitchAsk(null);
		if (!picked) return;
		setSwitching(true);
		const { result, error } = await actions.switchProfile(picked, includeDescendants);
		setSwitching(false);
		if (error || !result) { setSwitchNote({ text: error ?? 'The switch failed', problem: true }); return; }
		setSwitchNote(summarizeSwitch(result, d.name));
	};

	const onStreaming = async (enabled: boolean) => {
		const needsConfirm = await actions.setStreaming(enabled);
		if (needsConfirm) setConfirmStop(true);
	};

	return (
		<div className="backdrop sheet-backdrop" onClick={onClose}>
			<div className="sheet" role="dialog" aria-label="Session settings" onClick={(e) => e.stopPropagation()} data-testid="settings-sheet">
				<div className="sheet-grab" />
				<h2>Session settings</h2>
				<label className="row">
					<span>★ Favourite{favoriteBusy ? " …" : ""}</span>
					<input type="checkbox" className="switch" checked={d.state.favorite} disabled={favoriteBusy} onChange={(e) => void actions.setFavorite(e.target.checked)} />
				</label>
				<label className="row">
					<span>Model</span>
					<select value={choice.modelId} disabled={locked} onChange={(e) => actions.setTurnSettings({ modelId: e.target.value })} data-testid="model-select">
						{defaults.map((m) => <option key={m.id} value={m.id}>{m.displayName}</option>)}
						{groups.map((g) => (
							<optgroup key={g.label} label={g.label}>
								{g.models.map((m) => <option key={m.id} value={m.id} title={modelTitle(m)}>{m.displayName}</option>)}
								{g.hint && <option disabled value="">{g.hint}</option>}
							</optgroup>
						))}
					</select>
				</label>
				<label className="row">
					<span>Profile</span>
					<select value={choice.profileId ?? ''} disabled={locked || profiles.length === 0} onChange={(e) => actions.setTurnSettings({ profileId: e.target.value })} data-testid="profile-select">
						{profiles.length === 0 && <option value="">No ChatGPT profile</option>}
						{profiles.map((p) => <option key={p.id} value={p.id}>{p.displayName}{p.plan ? ` (${p.plan})` : ''}</option>)}
					</select>
				</label>
				<div className="row">
					<ActionButton actionKey={actionKeys.switchProfile(d.id)} label="Move session to this profile" className="btn small" disabled={!canSwitch} onClick={() => void onSwitchClick()} data-testid="profile-switch" />
				</div>
				{d.state.switchingToProfileName && <p className="hint" data-testid="profile-switching">Switching to {d.state.switchingToProfileName} when the running turn ends.</p>}
				{switchNote && <p className={switchNote.problem ? 'hint error' : 'hint'} role="status" data-testid="profile-switch-result">{switchNote.text}</p>}
				<label className="row">
					<span>Effort</span>
					<select value={choice.effort} disabled={locked} onChange={(e) => actions.setTurnSettings({ effort: e.target.value })} data-testid="effort-select">
						{efforts.map((x) => <option key={x.id} value={x.id} title={x.description}>{x.label}</option>)}
					</select>
				</label>
				{locked && <p className="hint">Model, profile and effort are locked while the streaming process is running.</p>}
				{hasStreaming(choice.engine) && (
					<label className="row">
						<span>Streaming{streamingBusy ? " …" : ""}</span>
						<input type="checkbox" className="switch" checked={d.isStreamingMode} disabled={streamingBusy} onChange={(e) => void onStreaming(e.target.checked)} />
					</label>
				)}
				{codex && (
					<div className="row codex-status" data-testid="codex-status">
						<span>Codex</span>
						<span className="codex-status-text">
							<span>{codex.status}</span>
							{codex.note && <span className="hint">{codex.note}</span>}
						</span>
					</div>
				)}
				{codex && <p className="hint" data-testid="codex-desktop-note">{DESKTOP_ONLY_NOTE}</p>}
				<button type="button" className="btn primary full" onClick={onClose}>Done</button>
			</div>
			{switchAsk && picked && (
				<ProfileSwitchDialog sessionName={d.name} profileName={pickedName} workerCount={switchAsk.workerCount}
					onChoose={(include) => void onSwitch(include)} onCancel={() => setSwitchAsk(null)} />
			)}
			{confirmStop && (
				<ConfirmDialog title="Turn streaming off" message="Stop the running Claude process for this session?" confirmLabel="Stop it" actionKey={actionKeys.streaming(d.id)}
					onCancel={() => setConfirmStop(false)}
					onConfirm={async () => { await actions.setStreaming(false, true); setConfirmStop(false); }} />
			)}
		</div>
	);
}
