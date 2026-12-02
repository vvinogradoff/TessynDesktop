import type { ButtonHTMLAttributes } from 'react';
import { useDelivery } from '../api/delivery';
import { deliveryLabel, isBusy } from '../lib/delivery';

interface Props extends Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'children'> {
	/** The delivery key of the action this button starts (the same key its `deliver` call uses). */
	actionKey: string;
	label: string;
}

/**
 * A button whose action is delivered to the desktop. It is disabled the moment the action starts; once the server has the request it shows
 * "…" in dark grey (waiting for the desktop) and "Retrying n/m…" while the server retries; it is back to its own text and colours when the
 * desktop has taken the request, and also when the delivery failed (the error is a toast).
 */
export function ActionButton({ actionKey, label, disabled, className, type = 'button', ...rest }: Props) {
	const delivery = useDelivery(actionKey);
	const busy = isBusy(delivery);
	return (
		<button {...rest} type={type} className={className} disabled={disabled || busy} aria-busy={busy || undefined}
			data-delivery={delivery.phase === 'idle' || delivery.phase === 'sending' ? undefined : delivery.phase}
			aria-label={rest['aria-label'] ?? (busy ? label : undefined)}>
			{deliveryLabel(delivery, label)}
		</button>
	);
}
