import axios from 'axios';

const apiClient = axios.create({
  withCredentials: true,
  headers: { Accept: 'application/json' }
});

apiClient.interceptors.response.use(
  (response) => response,
  (error) => {
    const status = error.response?.status;
    const message = status === 401
      ? 'Your session has expired. Sign in again to view your account.'
      : status === 503
        ? 'Account information is temporarily unavailable.'
        : error.response?.data?.message || 'Could not load account information. Try again.';
    return Promise.reject(Object.assign(new Error(message), { status, cause: error }));
  }
);

export default apiClient;
