import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Alert, Button, Flex, Typography } from 'antd';
import { DownloadOutlined } from '@ant-design/icons';
import { ApiFailure, errorCode, type Teacher } from '../api/panel';

const kitUrl = '/api/devices/workstation-kit';

export function AddDevice() {
  const { t } = useTranslation();
  const admin = useQueryClient().getQueryData<Teacher>(['session'])?.role === 'Admin';
  const kit = useQuery({ queryKey: ['devices', 'kit'], enabled: admin, retry: false, queryFn: async () => {
    const response = await fetch(kitUrl, { method: 'HEAD' });
    if (response.status === 401) window.dispatchEvent(new Event('scm-session-expired'));
    if (!response.ok) throw new ApiFailure(response.status === 404 ? 'kit_missing' :
      response.status === 403 ? 'forbidden' : 'unavailable', response.status);
    return true;
  } });
  return <Flex vertical gap={16} align="start">
    <Link to="/devices">← {t('devices.title')}</Link>
    <Typography.Title level={2}>{t('devices.connect')}</Typography.Title>
    {admin ? <>
      <ol>
        <li>{t('devices.unpackKit')}</li>
        <li>{t('devices.launchKit')}</li>
        <li>{t('devices.verifyJoin')}</li>
      </ol>
      {kit.isError && <Alert type="error" showIcon message={t(`panel.errors.${errorCode(kit.error)}`)} />}
      <Button type="primary" href={kit.data ? kitUrl : undefined} disabled={!kit.data} loading={kit.isPending}
        icon={<DownloadOutlined />}>{t('devices.downloadKit')}</Button>
    </> : <Alert type="warning" showIcon message={t('panel.errors.forbidden')} />}
  </Flex>;
}
