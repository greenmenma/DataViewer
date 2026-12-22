import { apiSend } from '../../../api/client';

/** 1 件だけの設定を保存する。 @param path "api/admin/" より後ろ */
export const saveOne =
  <T, B = T>(path: string, toBody: (value: T) => B = (value) => value as unknown as B) =>
  async (value: T, version: number, isConfirmed: boolean) => {
    const saved = await apiSend<{ version: number }>('PUT', `api/admin/${path}${isConfirmed ? '?confirmed=true' : ''}`, {
      value: toBody(value),
      version,
    });
    return { value, version: saved.version };
  };
