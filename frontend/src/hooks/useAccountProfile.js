import { useCallback, useEffect, useState } from 'react';
import apiClient from '../services/apiClient.js';

export default function useAccountProfile(profileUrl) {
  const [profile, setProfile] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  const refresh = useCallback(async () => {
    setLoading(true);
    setError('');
    try {
      const response = await apiClient.get(profileUrl);
      if (!response.data || typeof response.data !== 'object') {
        throw new Error('Account information is currently unavailable.');
      }
      setProfile(response.data);
    } catch (requestError) {
      setError(requestError.message || 'Could not load account information. Try again.');
    } finally {
      setLoading(false);
    }
  }, [profileUrl]);

  useEffect(() => { refresh(); }, [refresh]);
  return { profile, setProfile, loading, error, refresh };
}
