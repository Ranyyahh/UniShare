import { useEffect } from 'react';
import useAccountProfile from '../../hooks/useAccountProfile.js';

function initialsFor(profile) {
  if (profile?.isAdmin || profile?.role === 'ADMIN') return 'A';
  if (profile?.initials) return profile.initials.toUpperCase();
  const parts = (profile?.displayName || '').trim().split(/\s+/).filter(Boolean);
  return parts.length > 1
    ? `${parts[0][0]}${parts.at(-1)[0]}`.toUpperCase()
    : (parts[0]?.slice(0, 2).toUpperCase() || '?');
}

function fieldsFor(profile) {
  if (profile?.isAdmin || profile?.role === 'ADMIN') {
    return [
      ['Username', profile.username], ['Email address', profile.email],
      ['Contact number', profile.contactNumber], ['Role', profile.role], ['Admin since', profile.registered]
    ];
  }
  return [
    ['Student ID', profile?.studentId], ['Email address', profile?.email],
    ['Course / program', profile?.program], ['Year level', profile?.yearLevel],
    ['Section', profile?.section], ['Contact', profile?.phone],
    ['Verification status', profile?.verificationStatus], ['Role', profile?.role],
    ['Member since', profile?.registered]
  ];
}

export default function AccountProfile({ root }) {
  const { profile, loading, error, refresh } = useAccountProfile(root.dataset.profileUrl);

  useEffect(() => {
    const refreshOnOpen = () => refresh();
    document.addEventListener('unishare:refresh-profile', refreshOnOpen);
    return () => document.removeEventListener('unishare:refresh-profile', refreshOnOpen);
  }, [refresh]);

  useEffect(() => {
    if (profile) document.dispatchEvent(new CustomEvent('unishare:account-profile', { detail: profile }));
  }, [profile]);

  if (loading && !profile) return <div className="account-profile-loading" role="status"><span>Loading profile…</span></div>;
  if (error && !profile) return <div className="account-profile-error" role="status">{error}</div>;
  if (!profile) return null;

  const role = (profile.role || 'STUDENT').toUpperCase();
  const displayName = profile.displayName || 'Account';
  return <>
    <div className="account-profile-summary">
      <span className="account-avatar account-avatar--large" aria-hidden="true">{initialsFor(profile)}</span>
      <div>
        <h3>{displayName}</h3>
        <p>{role === 'ADMIN' ? 'UniShare Administrator' : 'QCU Student · Peer Rental Member'}</p>
      </div>
    </div>
    {error && <p className="account-profile-notice" role="status">{error}</p>}
    <dl className="account-profile-grid">
      {fieldsFor(profile).map(([label, value]) => <div className="account-profile-field" key={label}>
        <dt>{label}</dt><dd>{value || 'Not available'}</dd>
      </div>)}
    </dl>
  </>;
}
