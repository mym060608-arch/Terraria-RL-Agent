"""训练会话身份守卫；不改变 Phase 03 的回合与软重置语义。"""
from rl_agent.terraria_env import TerrariaEnv, EpisodeInterrupted


class TrainingTerrariaEnv(TerrariaEnv):
    def __init__(self, **kwargs):
        super().__init__(**kwargs)
        self._training_identity = None
        self._training_world = None
        self._training_stopped = False

    def _reject_session(self):
        self.close()
        raise EpisodeInterrupted("training_session_identity_changed")

    def _check_training_sample(self, sample):
        if sample is None:
            self.close()
            raise EpisodeInterrupted("no_snapshot")
        metadata = sample.metadata
        if metadata["transport_instance_id"] != self._training_identity[0]:
            self._reject_session()
        world = metadata["world_session_id"]
        if self._training_world is None:
            self._training_world = world
        elif self._training_world != world:
            self._reject_session()
        return sample

    def _status(self, action_id=None):
        status = super()._status(action_id)
        identity = (status["transport_instance_id"], status["action_world_id"])
        if self._training_identity is None:
            # 首次授权轮询就锁定身份，包括观测世界；尚未授权也不发送动作。
            self._training_identity = identity
        elif identity != self._training_identity:
            self._reject_session()
        if self._identity is None:
            # 授权等待与每次 reset 的入口仍核验观测世界，不能重新绑定。
            self._check_training_sample(self.client.observation_v2())
        return status

    def _sample(self):
        return self._check_training_sample(super()._sample())

    def reset(self, **kwargs):
        if self._training_stopped:
            raise EpisodeInterrupted("training_session_closed")
        return super().reset(**kwargs)

    def close(self):
        # 训练会话关闭后不可借 reset 重连；新尝试必须创建新会话并人工授权。
        self._training_stopped = True
        super().close()
